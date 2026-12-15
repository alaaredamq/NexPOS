using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.DTOs.Licensing;
using Application.IServices.Licensing;
using Common.Licensing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Tests.Api.Pos;
using Web.ShopNetwork;
using Xunit;

namespace Tests.Api.License;

/// <summary>
/// The shop's PCs over HTTP: who may manage them, connecting one with a one-time code, and that a PC which is not connected gets nothing at
/// all from the main PC. The host holds a licence that covers 3 PCs (the main PC plus 2) and a test header (<c>X-Test-Remote</c>) lets a
/// request pretend to come from another PC on the shop network: the in-process host has no real socket, and a request without an address
/// counts as the main PC's own.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TillDevicesApiTests : CatalogApiTestBase, IAsyncLifetime
{
    private const string RemoteHeader = "X-Test-Remote";
    private const string TillIp = "192.168.1.20";

    private static WebApplicationFactory<Program>? _host;
    private static readonly object HostGate = new();

    public TillDevicesApiTests(ApiFactory factory) : base(factory)
    {
    }

    private WebApplicationFactory<Program> Host
    {
        get
        {
            lock (HostGate)
            {
                return _host ??= Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<ILicenseService>();
                    services.AddSingleton<ILicenseService, ThreePcLicense>();
                    services.AddSingleton<IStartupFilter, FakeRemoteAddress>();
                    services.RemoveAll<IShopFirewall>();
                    services.AddSingleton<IShopFirewall, FakeFirewall>();
                }));
            }
        }
    }

    private sealed class ThreePcLicense : ILicenseService
    {
        public LicenseState GetState() => new()
        {
            Status = LicenseStatus.Active,
            MachineId = "TEST-TEST-TEST-TEST",
            BuildDate = DateOnly.FromDateTime(DateTime.Today),
            Seats = 3,
            Plan = Common.Licensing.LicensePlan.Pro,
        };

        public LicenseActivationResult Activate(string licenseKeyText) => throw new NotSupportedException();
        public void EnsureSalesAllowed() { }
    }

    private sealed class FakeRemoteAddress : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteHeader, out var ip)) context.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                await nextMiddleware();
            });
            next(app);
        };
    }

    private HttpClient Browser() =>
        Host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static HttpRequestMessage From(HttpRequestMessage request, string ip)
    {
        request.Headers.Add(RemoteHeader, ip);
        return request;
    }

    private async Task<HttpClient> SignedInAt(string user, string pin)
    {
        var browser = Browser();
        var response = await browser.SendAsync(Json(HttpMethod.Post, "/api/v1/auth/login", new { username = user, pin }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>Starts every test with no tills, whatever the previous test left in the shared database.</summary>
    public async Task InitializeAsync()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        var seats = await Body(await admin.GetAsync("/api/v1/devices"));
        foreach (var device in seats.GetProperty("devices").EnumerateArray())
            await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/devices/{device.GetProperty("id").GetInt32()}"));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> NewCode(HttpClient admin, string name = "Till 2")
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/devices/pairing-codes", new { name }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Body(response)).GetProperty("code").GetString()!;
    }

    /// <summary>An extra PC: what its connector adds to every request once it is connected.</summary>
    private sealed class ExtraPc(HttpClient browser, string ip)
    {
        public string? Token { get; private set; }

        public Task<HttpResponseMessage> Send(HttpRequestMessage request)
        {
            From(request, ip);
            if (Token is not null) request.Headers.Add(PcProtocol.TokenHeader, Token);
            return browser.SendAsync(request);
        }

        public async Task<HttpResponseMessage> Connect(string code)
        {
            var certificate = Host.Services.GetRequiredService<ShopCertificate>().Sha256;
            var nonce = PairingProof.NewNonce();
            var answer = await Send(Json(HttpMethod.Post, PcProtocol.Pair,
                new PairPcRequest(nonce, PairingProof.OfExtraPc(PairingProof.KeyOf(PairingProof.Normalize(code) ?? ""), certificate, nonce))));
            if (answer.IsSuccessStatusCode) Token = (await Body(answer)).GetProperty("token").GetString();
            return answer;
        }

        public async Task SignIn(string user = ApiFactory.CashierUser, string pin = ApiFactory.CashierPin) =>
            Assert.Equal(HttpStatusCode.OK, (await Send(Json(HttpMethod.Post, "/api/v1/auth/login", new { username = user, pin }))).StatusCode);

        public required WebApplicationFactory<Program> Host { get; init; }
    }

    private ExtraPc AnotherPc(string ip = TillIp) => new(Browser(), ip) { Host = Host };

    /// <summary>A cashier signed in on a PC that is connected.</summary>
    private async Task<ExtraPc> ConnectedPc(HttpClient admin, string name = "Till 2")
    {
        var pc = AnotherPc();
        Assert.Equal(HttpStatusCode.OK, (await pc.Connect(await NewCode(admin, name))).StatusCode);
        await pc.SignIn();
        return pc;
    }

    /// <summary>A sale attempt with an empty body: it only matters whether the gate lets it through (then validation says 400) or refuses it (403).</summary>
    private static HttpRequestMessage SaleAttempt() => Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", new { });

    // ---- who may manage tills ----------------------------------------------------------------------------------

    [Fact]
    public async Task Managing_tills_needs_a_signed_in_administrator()
    {
        var anonymous = Browser();
        await AssertProblem(await anonymous.GetAsync("/api/v1/devices"), HttpStatusCode.Unauthorized, "unauthenticated");
        await AssertProblem(await anonymous.SendAsync(Json(HttpMethod.Post, "/api/v1/devices/pairing-codes", new { name = "x" })), HttpStatusCode.Unauthorized, "unauthenticated");
        await AssertProblem(await anonymous.SendAsync(Json(HttpMethod.Delete, "/api/v1/devices/1")), HttpStatusCode.Unauthorized, "unauthenticated");

        var cashier = await SignedInAt(ApiFactory.CashierUser, ApiFactory.CashierPin);
        await AssertProblem(await cashier.GetAsync("/api/v1/devices"), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblem(await cashier.SendAsync(Json(HttpMethod.Post, "/api/v1/devices/pairing-codes", new { name = "x" })), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblem(await cashier.SendAsync(Json(HttpMethod.Delete, "/api/v1/devices/1")), HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task The_administrator_sees_the_package()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);

        var seats = await Body(await admin.GetAsync("/api/v1/devices"));

        Assert.Equal(3, seats.GetProperty("seats").GetInt32());
        Assert.Equal(2, seats.GetProperty("tillSeats").GetInt32());
        Assert.Equal(0, seats.GetProperty("used").GetInt32());
        Assert.True(seats.GetProperty("enforced").GetBoolean());
        Assert.Empty(seats.GetProperty("devices").EnumerateArray());
    }

    [Fact]
    public async Task Adding_a_till_returns_a_code_and_holds_a_seat_until_the_package_is_full()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);

        var first = await Body(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/devices/pairing-codes", new { name = "Till 2" })));
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", first.GetProperty("code").GetString()!);
        await NewCode(admin, "Till 3");

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/devices/pairing-codes", new { name = "Till 4" })),
            HttpStatusCode.Conflict, "seats_full");

        var seats = await Body(await admin.GetAsync("/api/v1/devices"));
        Assert.Equal(2, seats.GetProperty("used").GetInt32());
        Assert.All(seats.GetProperty("devices").EnumerateArray(), d => Assert.Equal("Pending", d.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task A_till_needs_a_name()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/devices/pairing-codes", new { name = "" })),
            HttpStatusCode.BadRequest, "validation_failed");
    }

    // ---- connecting --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("GET", "/")]
    [InlineData("GET", "/app/login")]
    [InlineData("GET", "/api/v1/session")]
    [InlineData("GET", "/api/v1/devices/me")]
    [InlineData("POST", "/api/v1/auth/login")]
    [InlineData("GET", "/images/logo.svg")]
    [InlineData("GET", "/api/Health")]
    [InlineData("GET", PcProtocol.Hello)]
    [InlineData("GET", PcProtocol.NextJob)]
    public async Task A_pc_that_is_not_connected_gets_nothing(string method, string url)
    {
        var answer = await AnotherPc().Send(Json(new HttpMethod(method), url));

        await AssertProblem(answer, HttpStatusCode.Forbidden, "device_not_registered");
        Assert.Equal("device_not_registered", Assert.Single(answer.Headers.GetValues(PcProtocol.RefusedHeader)));
    }

    [Fact]
    public async Task A_made_up_token_or_a_forged_address_does_not_open_the_door()
    {
        var request = Json(HttpMethod.Get, "/api/v1/session");
        request.Headers.Add(PcProtocol.TokenHeader, "nxt_made-up");
        request.Headers.Add("X-Forwarded-For", "127.0.0.1");
        request.Headers.Add("X-Real-IP", "127.0.0.1");

        await AssertProblem(await AnotherPc().Send(request), HttpStatusCode.Forbidden, "device_not_registered");
    }

    [Fact]
    public async Task The_main_pc_itself_needs_no_token()
    {
        var mainPc = await SignedInAt(ApiFactory.CashierUser, ApiFactory.CashierPin);

        Assert.Equal(HttpStatusCode.BadRequest, (await mainPc.SendAsync(SaleAttempt())).StatusCode); // past the door: the empty body is what fails
        var me = await Body(await mainPc.GetAsync("/api/v1/devices/me"));
        Assert.True(me.GetProperty("isServer").GetBoolean());
    }

    [Fact]
    public async Task Connecting_with_a_code_lets_the_pc_work_and_names_it()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);

        var pc = await ConnectedPc(admin, "Back counter");

        Assert.Equal(HttpStatusCode.BadRequest, (await pc.Send(SaleAttempt())).StatusCode);
        var me = await Body(await pc.Send(Json(HttpMethod.Get, "/api/v1/devices/me")));
        Assert.False(me.GetProperty("isServer").GetBoolean());
        Assert.Equal("Back counter", me.GetProperty("name").GetString());
        var device = Assert.Single((await Body(await admin.GetAsync("/api/v1/devices"))).GetProperty("devices").EnumerateArray());
        Assert.Equal("Active", device.GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_code_works_once_and_a_wrong_one_is_refused()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        var code = await NewCode(admin);

        await AssertProblem(await AnotherPc("192.168.1.31").Connect("WRONGCOD"), HttpStatusCode.BadRequest, "invalid_pairing_code");
        Assert.Equal(HttpStatusCode.OK, (await AnotherPc().Connect(code)).StatusCode);
        await AssertProblem(await AnotherPc("192.168.1.32").Connect(code), HttpStatusCode.BadRequest, "invalid_pairing_code");
    }

    [Fact]
    public async Task Guessing_codes_from_one_pc_gets_throttled()
    {
        var pc = AnotherPc("192.168.1.99");
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.BadRequest, (await pc.Connect("AAAA-AAAA")).StatusCode);

        await AssertProblem(await pc.Connect("AAAA-AAAA"), HttpStatusCode.TooManyRequests, "rate_limited");
    }

    [Fact]
    public async Task Removing_a_pc_cuts_it_off_at_once_and_frees_its_seat()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        var pc = await ConnectedPc(admin);
        var id = (await Body(await admin.GetAsync("/api/v1/devices"))).GetProperty("devices")[0].GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/devices/{id}"))).StatusCode);

        await AssertProblem(await pc.Send(SaleAttempt()), HttpStatusCode.Forbidden, "device_not_registered");
        Assert.Equal(0, (await Body(await admin.GetAsync("/api/v1/devices"))).GetProperty("used").GetInt32());
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/devices/{id}")), HttpStatusCode.NotFound, "not_found");
    }

    // ---- what only the main PC's own screen may do -----------------------------------------------------------------

    [Fact]
    public async Task An_extra_pc_cannot_open_the_network_or_change_the_main_pcs_role()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        var pc = await ConnectedPc(admin);
        await pc.SignIn(ApiFactory.AdminUser, ApiFactory.AdminPin);

        await AssertProblem(await pc.Send(Json(HttpMethod.Put, "/api/v1/shop-network", new { enabled = true })), HttpStatusCode.Forbidden, "main_pc_only");
        await AssertProblem(await pc.Send(Json(HttpMethod.Post, "/api/v1/shop-network/become-extra")), HttpStatusCode.Forbidden, "main_pc_only");
    }

    [Fact]
    public async Task The_shop_network_is_for_administrators()
    {
        var cashier = await SignedInAt(ApiFactory.CashierUser, ApiFactory.CashierPin);

        await AssertProblem(await cashier.GetAsync("/api/v1/shop-network"), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblem(await cashier.SendAsync(Json(HttpMethod.Put, "/api/v1/shop-network", new { enabled = true })), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblem(await cashier.SendAsync(Json(HttpMethod.Post, "/api/v1/shop-network/become-extra")), HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task The_network_stays_closed_when_windows_is_not_given_permission()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        FakeFirewall.Allow = false;
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/shop-network", new { enabled = true })), HttpStatusCode.Conflict, "firewall_refused");
        Assert.False((await Body(await admin.GetAsync("/api/v1/shop-network"))).GetProperty("enabled").GetBoolean());

        FakeFirewall.Allow = true;
        Assert.True((await Body(await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/shop-network", new { enabled = true })))).GetProperty("enabled").GetBoolean());
        Assert.False((await Body(await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/shop-network", new { enabled = false })))).GetProperty("enabled").GetBoolean());
    }

    /// <summary>The real one would make Windows ask whoever runs the tests.</summary>
    private sealed class FakeFirewall : IShopFirewall
    {
        public static bool Allow { get; set; }
        private bool _open;
        public bool IsOpen(int port) => _open;
        public Task<bool> OpenAsync(int port, CancellationToken ct = default) => Task.FromResult(_open = Allow);
    }

    // ---- which PC sold it ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Receipts_and_drawers_remember_the_pc_and_can_be_listed_by_it()
    {
        const int product = 25;
        const string drawer = "/api/v1/cash-drawer";
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        var pc = await ConnectedPc(admin, "Front desk");

        async Task<JsonElement> Ok(Func<HttpRequestMessage, Task<HttpResponseMessage>> send, HttpMethod method, string url, object? body = null)
        {
            var answer = await send(Json(method, url, body));
            Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
            return await Body(answer);
        }

        async Task<string> SellAt(Func<HttpRequestMessage, Task<HttpResponseMessage>> send)
        {
            var cart = PosTestKit.Cart(1, [PosTestKit.Line(product)]);
            var total = (await Ok(send, HttpMethod.Post, "/api/v1/pos/price", cart)).GetProperty("total").GetDecimal();
            return (await Ok(send, HttpMethod.Post, "/api/v1/pos/sales/checkout", PosTestKit.Checkout(cart, total))).GetProperty("receiptNumber").GetString()!;
        }

        // An earlier test of the run may have left the cashier's drawer open.
        var current = await Ok(pc.Send, HttpMethod.Get, $"{drawer}/current");
        if (current.GetProperty("status").GetProperty("isOpen").GetBoolean())
            await Ok(admin.SendAsync, HttpMethod.Post, $"{drawer}/sessions/{current.GetProperty("session").GetProperty("id").GetInt32()}/close", new { actualCash = 0 });
        var session = (await Ok(pc.Send, HttpMethod.Post, $"{drawer}/open", new { openingCash = 10 })).GetProperty("id").GetInt32();

        var there = await SellAt(pc.Send);
        var here = await SellAt(admin.SendAsync);

        async Task<string[]> Numbers(string query) => (await Ok(admin.SendAsync, HttpMethod.Get, $"/api/v1/receipts?pageSize=100{query}"))
            .GetProperty("items").EnumerateArray().Select(r => r.GetProperty("receiptNumber").GetString()!).ToArray();
        Assert.Equal([there], await Numbers("&pc=Front%20desk"));
        var main = await Numbers("&pc=%40main");
        Assert.Contains(here, main);
        Assert.DoesNotContain(there, main);
        Assert.Contains("Front desk", (await Ok(admin.SendAsync, HttpMethod.Get, "/api/v1/receipts/pcs")).EnumerateArray().Select(n => n.GetString()));
        await Ok(admin.SendAsync, HttpMethod.Post, $"{drawer}/sessions/{session}/close", new { actualCash = 0 });
        Assert.Equal("Front desk", (await Ok(admin.SendAsync, HttpMethod.Get, $"{drawer}/sessions/{session}/z-report")).GetProperty("pcName").GetString());
    }

    // ---- printers ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_pc_has_its_own_printer_and_prints_on_it()
    {
        var admin = await SignedInAt(ApiFactory.AdminUser, ApiFactory.AdminPin);
        var pc = await ConnectedPc(admin);
        await pc.SignIn(ApiFactory.AdminUser, ApiFactory.AdminPin);
        object Printer(string name) => new { receiptPrinterName = name, openDrawerOnCashSales = true, stickerWidthMm = 40, stickerHeightMm = 25 };
        await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/settings/printing", Printer("Main printer")));

        Assert.Equal("", (await Body(await pc.Send(Json(HttpMethod.Get, "/api/v1/settings/printing")))).GetProperty("receiptPrinterName").GetString());
        await pc.Send(Json(HttpMethod.Put, "/api/v1/settings/printing", Printer("Back printer")));

        Assert.Equal("Main printer", (await Body(await admin.GetAsync("/api/v1/settings/printing"))).GetProperty("receiptPrinterName").GetString());
        Assert.Equal("Back printer", (await Body(await pc.Send(Json(HttpMethod.Get, "/api/v1/settings/printing")))).GetProperty("receiptPrinterName").GetString());

        // A test slip asked for at the extra PC waits there as a job; the extra PC takes it and says how it went.
        var slip = pc.Send(Json(HttpMethod.Post, "/api/v1/settings/printers/test", new { printerName = "Back printer" }));
        var printed = new List<string>();
        while (!slip.IsCompleted)
        {
            var next = pc.Send(Json(HttpMethod.Get, PcProtocol.NextJob));
            if (await Task.WhenAny(next, slip) == slip) break;
            var job = (await (await next).Content.ReadFromJsonAsync<PrintJob>(PcProtocol.Json))!;
            printed.Add($"{job.Kind} {job.Printer}");
            await pc.Send(Json(HttpMethod.Post, PcProtocol.JobDone, new { id = job.Id, ok = true }));
        }
        Assert.True((await Body(await slip)).GetProperty("printed").GetBoolean());
        Assert.Equal("Text Back printer", Assert.Single(printed));
        await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/settings/printing", Printer("")));
    }
}
