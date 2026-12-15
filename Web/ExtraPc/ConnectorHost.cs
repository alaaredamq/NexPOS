using System.Net;
using Application.IServices.Licensing;
using Core.IRepositories.PrinterTransport;
using Infrastructure.Data;
using Infrastructure.Repositories.PrinterTransport;
using Microsoft.Extensions.Primitives;
using Serilog;
using Web.Api.Infrastructure;
using Web.ShopNetwork;

namespace Web.ExtraPc;

/// <summary>
/// What runs on an extra PC instead of the server: no database, nothing open to the network. It answers on this PC's usual local address, so
/// the desktop window (or a browser here) works as on the main PC, and passes everything to the main PC over the encrypted line. When there is no main
/// PC to show, it shows its own page: which PC is this, connect, "the main PC does not answer".
/// </summary>
public static class ConnectorHost
{
    private static readonly HashSet<string> NotForwarded = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "TE", "Trailer", "Transfer-Encoding", "Upgrade",
        "X-Real-IP", "X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host", PcProtocol.TokenHeader,
    };

    /// <summary>
    /// On an extra PC always. Otherwise only to ask a new PC what it is: the desktop app started it (nobody else can answer a question) and there
    /// is no database yet, so a shop that updates never sees the question.
    /// </summary>
    public static bool IsNeeded(string[] args, ThisPc thisPc) =>
        !args.Any(a => a.StartsWith("--dump-api-contract", StringComparison.Ordinal) || a.StartsWith("--seed", StringComparison.Ordinal))
        && (thisPc.IsExtra
            || (thisPc.Unknown && Environment.GetEnvironmentVariable("NEXPOS_DESKTOP") == "1" && !File.Exists(AppDataPathProvider.GetDatabaseFilePath())));

    /// <summary>Runs until the app closes. True when this PC turned out to be the main PC: the server should start now.</summary>
    public static async Task<bool> RunAsync(string[] args, ThisPc thisPc)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Host.UseSerilog((context, log) => log.MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("System", Serilog.Events.LogEventLevel.Warning)
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(Environment.GetEnvironmentVariable("NEXPOS_LOG_DIR") is { Length: > 0 } folder ? folder : Path.Combine(context.HostingEnvironment.ContentRootPath, "logs"), "connector-.txt"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14));
        // A pictures import or a restore is as big here as at the main PC, which has its own limits.
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = null);
        builder.Services.AddSingleton(thisPc);
        builder.Services.AddSingleton<MainPcClient>();
        builder.Services.AddHostedService(s => s.GetRequiredService<MainPcClient>());
        if (Environment.GetEnvironmentVariable("NEXPOS_DEMO") == "1") builder.Services.AddSingleton<IPrinterTransport, DemoPrinterTransport>();
        else builder.Services.AddSingleton<IPrinterTransport, Win32PrinterTransport>();
        builder.Services.AddHostedService<PrintAgent>();

        await using var app = builder.Build();
        var mainPc = app.Services.GetRequiredService<MainPcClient>();
        var becameMain = false;

        var own = app.MapGroup(PcProtocol.Prefix);
        // As for api/v1: another site's page cannot set this header, so it cannot make this PC connect or disconnect.
        own.AddEndpointFilter(async (context, next) => HttpMethods.IsGet(context.HttpContext.Request.Method)
            || context.HttpContext.Request.Headers[ApiPaths.ClientHeader] == ApiPaths.ClientHeaderValue ? await next(context) : Results.StatusCode(403));
        own.MapGet("/state", () => new { unknown = thisPc.Unknown, paired = thisPc.Link is not null, up = mainPc.IsUp, refused = mainPc.RefusedWith, mainPc = thisPc.Link?.MainPc, name = thisPc.Link?.Name });
        own.MapGet("/logo.svg", () => Results.Stream(Resource("ExtraPc.logo.svg"), "image/svg+xml"));
        own.MapPost("/main", (IHostApplicationLifetime lifetime, HttpResponse response) =>
        {
            thisPc.BecomeMain();
            becameMain = true;
            response.OnCompleted(() => { lifetime.StopApplication(); return Task.CompletedTask; });
            return Results.NoContent();
        });
        own.MapPost("/extra", () => { thisPc.BecomeExtra(); return Results.NoContent(); });
        own.MapPost("/pair", async (PairForm form, CancellationToken ct) => await mainPc.PairAsync(form.Host ?? "", form.Code ?? "", ct) is { } failed ? Results.BadRequest(new { code = failed }) : Results.NoContent());
        own.MapPost("/move", async (PairForm form, CancellationToken ct) => await mainPc.MoveToAsync(form.Host ?? "", ct) ? Results.NoContent() : Results.BadRequest(new { code = ApiCodes.MainPcUnreachable }));
        own.MapPost("/disconnect", () => { mainPc.Disconnect(); return Results.NoContent(); });
        app.MapFallback("{*path}", context => ForwardAsync(context, thisPc, mainPc));

        // So the window opens on the main PC's screens at once, not on "connecting" first.
        await mainPc.CheckAsync(CancellationToken.None);
        await app.RunAsync();
        return becameMain;
    }

    private sealed record PairForm(string? Host, string? Code);

    private static async Task ForwardAsync(HttpContext context, ThisPc thisPc, MainPcClient mainPc)
    {
        if (thisPc.Link is null || !mainPc.IsUp || mainPc.RefusedWith is not null)
        {
            await WithoutMainPcAsync(context, mainPc);
            return;
        }

        var incoming = context.Request;
        using var line = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, mainPc.Line);
        using var request = new HttpRequestMessage(new HttpMethod(incoming.Method), (Uri?)null);
        if (incoming.ContentLength > 0 || incoming.Headers.ContainsKey("Transfer-Encoding")) request.Content = new StreamContent(incoming.Body);
        foreach (var (name, values) in incoming.Headers)
        {
            if (NotForwarded.Contains(name) || name.StartsWith(':')) continue;
            // Host goes along as it is: the main PC then makes links and cookies that fit this PC's address.
            if (!request.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values)) request.Content?.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values);
        }

        try
        {
            using var answer = await mainPc.SendAsync(request, incoming.PathBase + incoming.Path.ToUriComponent() + incoming.QueryString, line.Token);
            if (mainPc.RefusedWith is not null)
            {
                await WithoutMainPcAsync(context, mainPc);
                return;
            }
            context.Response.StatusCode = (int)answer.StatusCode;
            foreach (var (name, values) in answer.Headers.Concat(answer.Content.Headers))
                if (!NotForwarded.Contains(name)) context.Response.Headers[name] = new StringValues(values.ToArray());
            if (answer.StatusCode is not (HttpStatusCode.NoContent or HttpStatusCode.NotModified))
                await answer.Content.CopyToAsync(context.Response.Body, line.Token);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            if (context.RequestAborted.IsCancellationRequested) return;
            // Half an answer cannot be taken back: cut it, so the browser sees a failure and not a short page.
            if (context.Response.HasStarted) context.Abort();
            else await WithoutMainPcAsync(context, mainPc);
        }
    }

    /// <summary>A page gets this PC's own page (which reloads by itself when the main PC is back); a call from an open screen gets a code it knows.</summary>
    private static async Task WithoutMainPcAsync(HttpContext context, MainPcClient mainPc)
    {
        context.Response.Clear();
        context.Response.Headers.CacheControl = "no-store";
        var isPage = HttpMethods.IsGet(context.Request.Method) && !ApiPaths.IsV1(context.Request)
            && (context.Request.Headers.Accept.ToString() is "" || context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase));
        if (isPage)
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            await using var page = Resource("ExtraPc.page.html");
            await page.CopyToAsync(context.Response.Body, context.RequestAborted);
            return;
        }

        var refused = mainPc.RefusedWith is not null;
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new
        {
            title = refused ? "This PC is no longer connected to the main PC." : "The main PC does not answer.",
            status = 503,
            code = refused ? ApiCodes.MainPcRefused : ApiCodes.MainPcUnreachable,
        }, options: null, contentType: "application/problem+json", context.RequestAborted);
    }

    private static Stream Resource(string name) => typeof(ConnectorHost).Assembly.GetManifestResourceStream(name)!;
}
