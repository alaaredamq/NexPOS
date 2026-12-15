using System.Net;
using Common.Licensing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Web.ExtraPc;
using Web.ShopNetwork;
using Xunit;

namespace Tests.ShopNetwork;

/// <summary>The line between an extra PC and the main PC, over a real encrypted connection on this machine.</summary>
public sealed class ExtraPcTests : IAsyncLifetime
{
    private const string Code = "K7MQ2XWP";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "extra-pc-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _mainPc;
    private int _port;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_folder);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_mainPc is not null) await _mainPc.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>Only the calls between the two PCs; the door itself is tested with the whole app in TillDevicesApiTests.</summary>
    private async Task StartMainPc(string certificateFile = "main.pfx", string code = Code, bool honest = true)
    {
        var certificate = new ShopCertificate(Path.Combine(_folder, certificateFile));
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, _port, l => l.UseHttps(certificate.Value)));
        var app = builder.Build();
        app.Run(async context =>
        {
            if (context.Request.Path == PcProtocol.Pair)
            {
                var asked = (await context.Request.ReadFromJsonAsync<PairPcRequest>(PcProtocol.Json))!;
                var key = PairingProof.KeyOf(code);
                if (!PairingProof.Matches(PairingProof.OfExtraPc(key, certificate.Sha256, asked.Nonce), asked.Proof) && honest)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new { code = "invalid_pairing_code" });
                    return;
                }
                await context.Response.WriteAsJsonAsync(new PairPcAnswer("token-1", PairingProof.OfMainPc(key, certificate.Sha256, asked.Nonce, "token-1"), "Till 2", "SHOP", ["127.0.0.1"]), PcProtocol.Json);
                return;
            }
            if (context.Request.Headers[PcProtocol.TokenHeader] != "token-1")
            {
                context.Response.Headers[PcProtocol.RefusedHeader] = "device_not_registered";
                context.Response.StatusCode = 403;
                return;
            }
            await context.Response.WriteAsJsonAsync(new HelloAnswer("Till 2", "SHOP", ["127.0.0.1"]), PcProtocol.Json);
        });
        await app.StartAsync();
        _port = new Uri(app.Urls.Single()).Port;
        _mainPc = app;
    }

    private async Task StopMainPc()
    {
        await _mainPc!.DisposeAsync();
        _mainPc = null;
    }

    private ThisPc NewThisPc() => new(Path.Combine(_folder, "this-pc.json"));
    private static MainPcClient Line(ThisPc pc) => new(pc, NullLogger<MainPcClient>.Instance);

    [Fact]
    public async Task Connecting_remembers_the_main_pc_and_survives_a_restart()
    {
        await StartMainPc();
        var pc = NewThisPc();
        Assert.True(pc.Unknown);

        Assert.Null(await Line(pc).PairAsync($"127.0.0.1:{_port}", "k7mq-2xwp", CancellationToken.None));

        var later = NewThisPc();
        Assert.True(later.IsExtra);
        Assert.Equal("Till 2", later.Link!.Name);
        var line = Line(later);
        Assert.True(await line.CheckAsync(CancellationToken.None));
        Assert.True(line.IsUp);
        Assert.Null(line.RefusedWith);
    }

    [Fact]
    public async Task A_wrong_code_and_an_address_where_nobody_answers_say_so()
    {
        await StartMainPc();
        var pc = NewThisPc();

        Assert.Equal("invalid_pairing_code", await Line(pc).PairAsync($"127.0.0.1:{_port}", "AAAA-AAAA", CancellationToken.None));
        Assert.Equal("invalid_pairing_code", await Line(pc).PairAsync($"127.0.0.1:{_port}", "short", CancellationToken.None));
        await StopMainPc();
        Assert.Equal("main_pc_unreachable", await Line(pc).PairAsync($"127.0.0.1:{_port}", Code, CancellationToken.None));
        Assert.Null(pc.Link);
    }

    [Fact]
    public async Task A_pc_that_does_not_know_the_code_cannot_pose_as_the_main_pc()
    {
        await StartMainPc(code: "ZZZZZZZZ", honest: false); // answers "yes" to anyone
        var pc = NewThisPc();

        Assert.Equal("invalid_pairing_code", await Line(pc).PairAsync($"127.0.0.1:{_port}", Code, CancellationToken.None));
        Assert.Null(pc.Link);
    }

    [Fact]
    public async Task After_connecting_only_that_certificate_is_the_main_pc()
    {
        await StartMainPc();
        var pc = NewThisPc();
        await Line(pc).PairAsync($"127.0.0.1:{_port}", Code, CancellationToken.None);
        await StopMainPc();

        await StartMainPc("another.pfx"); // same address and port, another PC
        var line = Line(pc);

        Assert.False(await line.CheckAsync(CancellationToken.None));
        Assert.False(line.IsUp);
        // Refused, or timed out while being refused: either way nothing was sent. ConnectorHost answers both with "the main PC does not answer".
        var refused = await Record.ExceptionAsync(() => line.SendAsync(new HttpRequestMessage(HttpMethod.Get, (Uri?)null), "/", CancellationToken.None));
        Assert.True(refused is HttpRequestException or OperationCanceledException, $"{refused}");
    }

    [Fact]
    public async Task Losing_the_main_pc_lets_go_of_everything_that_waits_for_it()
    {
        await StartMainPc();
        var pc = NewThisPc();
        var line = Line(pc);
        await line.PairAsync($"127.0.0.1:{_port}", Code, CancellationToken.None);
        var waiting = line.Line;
        await line.StartAsync(CancellationToken.None);

        await StopMainPc();

        for (var i = 0; i < 200 && line.IsUp; i++) await Task.Delay(100);
        Assert.False(line.IsUp);
        Assert.True(waiting.IsCancellationRequested);
        await line.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void A_pc_without_a_file_is_not_asked_unless_it_is_new_and_has_the_desktop_window()
    {
        var pc = NewThisPc();
        Environment.SetEnvironmentVariable("NEXPOS_DESKTOP", null);

        Assert.False(ConnectorHost.IsNeeded([], pc)); // a shop that ran before this existed, a service, a developer
        pc.BecomeExtra();
        Assert.True(ConnectorHost.IsNeeded([], pc));
        Assert.False(ConnectorHost.IsNeeded(["--dump-api-contract", "x"], pc));
        pc.BecomeMain();
        Assert.False(ConnectorHost.IsNeeded([], pc));
    }

    [Fact]
    public async Task A_print_job_nobody_takes_is_dropped_and_not_printed_later()
    {
        var jobs = new PcPrintJobs();
        var result = await Task.Run(() => jobs.Run(1, PrintJobKind.Text, "P"));

        Assert.Null(result);
        Assert.Null(await jobs.NextAsync(1, TimeSpan.FromMilliseconds(50), CancellationToken.None));
    }

    [Fact]
    public async Task A_print_job_goes_to_its_own_pc_only()
    {
        var jobs = new PcPrintJobs();
        var running = Task.Run(() => jobs.Run(1, PrintJobKind.Text, "P"));

        Assert.Null(await jobs.NextAsync(2, TimeSpan.FromMilliseconds(200), CancellationToken.None));
        var job = (await jobs.NextAsync(1, TimeSpan.FromSeconds(5), CancellationToken.None))!;
        jobs.Done(2, new PrintJobResult(job.Id, true)); // another PC cannot answer for it
        Assert.False(running.IsCompleted);
        jobs.Done(1, new PrintJobResult(job.Id, true));
        Assert.True((await running)!.Ok);
    }

    [Fact]
    public void The_network_address_is_listed_only_while_it_is_open()
    {
        var path = Path.Combine(_folder, "shop-network.json");
        var settings = new ShopNetworkSettings(path, "http://localhost:5000");
        Assert.Equal("http://localhost:5000", settings.Kestrel["Endpoints:Local0:Url"]);
        Assert.Null(settings.Kestrel["Endpoints:ShopNetwork:Url"]);

        settings.Save(true);
        Assert.StartsWith("https://*:", settings.Kestrel["Endpoints:ShopNetwork:Url"]);
        Assert.True(new ShopNetworkSettings(path, "http://localhost:5000").Enabled);

        settings.Save(false);
        Assert.Null(settings.Kestrel["Endpoints:ShopNetwork:Url"]);
    }
}
