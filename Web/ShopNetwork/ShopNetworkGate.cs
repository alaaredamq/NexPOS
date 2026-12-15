using System.Collections.Concurrent;
using Application.DTOs.Licensing;
using Application.IServices.Licensing;
using Core.Auditing;
using Core.Entities.Logging;
using Web.Api.Infrastructure;

namespace Web.ShopNetwork;

/// <summary>
/// The door to the shop network, in front of everything else. A request from this PC passes. One from any other PC must carry the token that PC
/// got when it was paired, for a seat the licence covers; without it nothing is answered but the pairing itself, not even the sign-in page.
/// Also answers the calls between the two PCs (<see cref="PcProtocol"/>).
/// </summary>
public sealed class ShopNetworkGate(RequestDelegate next, ShopCertificate certificate, PcPrintJobs jobs, PcSeats seats)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (CurrentPc.IsMainPc(context))
        {
            await next(context);
            return;
        }

        var request = context.Request;
        if (request.Path == PcProtocol.Pair && HttpMethods.IsPost(request.Method))
        {
            await PairAsync(context);
            return;
        }

        var check = await seats.CheckAsync(context, request.Headers[PcProtocol.TokenHeader].ToString());
        if (check.Access != TillAccess.Allowed)
        {
            var code = check.Access == TillAccess.SeatsExceeded ? ApiCodes.SeatsExceeded : ApiCodes.DeviceNotRegistered;
            context.Response.Headers[PcProtocol.RefusedHeader] = code;
            await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, code);
            return;
        }
        CurrentPc.Set(context, check.Id!.Value, check.Name!);

        if (request.Path.StartsWithSegments(PcProtocol.Prefix))
        {
            await AnswerAsync(context, check.Id.Value, check.Name!);
            return;
        }

        // The person at the extra PC is on its own http://localhost, behind its connector: cookies and redirects must fit that address.
        request.Scheme = "http";
        foreach (var forged in (string[])["X-Real-IP", "X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host"]) request.Headers.Remove(forged);
        await next(context);
    }

    private async Task PairAsync(HttpContext context)
    {
        var ct = context.RequestAborted;
        PairPcRequest? body;
        try { body = await context.Request.ReadFromJsonAsync<PairPcRequest>(PcProtocol.Json, ct); }
        catch (System.Text.Json.JsonException) { body = null; }

        var address = context.Connection.RemoteIpAddress!.ToString();
        var result = await context.RequestServices.GetRequiredService<ITillDeviceService>().PairAsync(body?.Nonce, body?.Proof, certificate.Sha256, address, ct);
        if (result.Outcome != PairOutcome.Success)
        {
            var (status, code) = result.Outcome switch
            {
                PairOutcome.TooManyAttempts => (StatusCodes.Status429TooManyRequests, ApiCodes.RateLimited),
                PairOutcome.SeatsFull => (StatusCodes.Status409Conflict, ApiCodes.SeatsFull),
                PairOutcome.LicenseInactive => (StatusCodes.Status403Forbidden, ApiCodes.LicenseSalesStopped),
                _ => (StatusCodes.Status400BadRequest, ApiCodes.InvalidPairingCode),
            };
            await ApiProblem.WriteAsync(context, status, code);
            return;
        }

        context.RequestServices.GetRequiredService<IAuditTrail>().LogBusiness(AuditActions.PcConnected,
            $"The PC '{result.Name}' was connected from {address}", "License", entityLabel: result.Name);
        await context.Response.WriteAsJsonAsync(
            new PairPcAnswer(result.Token!, result.Proof!, result.Name!, Environment.MachineName, ShopAddresses.OfThisPc()), PcProtocol.Json, ct);
    }

    private async Task AnswerAsync(HttpContext context, int pc, string name)
    {
        var ct = context.RequestAborted;
        switch (context.Request.Path.Value)
        {
            case PcProtocol.Hello:
                await context.Response.WriteAsJsonAsync(new HelloAnswer(name, Environment.MachineName, ShopAddresses.OfThisPc()), PcProtocol.Json, ct);
                return;
            case PcProtocol.NextJob:
                try
                {
                    if (await jobs.NextAsync(pc, PcProtocol.JobWait, ct) is { } job) await context.Response.WriteAsJsonAsync(job, PcProtocol.Json, ct);
                    else context.Response.StatusCode = StatusCodes.Status204NoContent;
                }
                catch (OperationCanceledException) { /* the PC went away */ }
                return;
            case PcProtocol.JobDone when HttpMethods.IsPost(context.Request.Method):
                if (await context.Request.ReadFromJsonAsync<PrintJobResult>(PcProtocol.Json, ct) is { } result) jobs.Done(pc, result);
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            default:
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
        }
    }
}

/// <summary>Remembers for a few seconds which tokens are good, so a page with fifty files does not ask the database fifty times.</summary>
public sealed class PcSeats
{
    private static readonly TimeSpan Remembered = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, (TillCheck Check, long Until)> _known = new();

    public async Task<TillCheck> CheckAsync(HttpContext context, string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200) return new TillCheck(TillAccess.NotRegistered);
        if (_known.TryGetValue(token, out var known) && known.Until > Environment.TickCount64) return known.Check;

        var check = await context.RequestServices.GetRequiredService<ITillDeviceService>().CheckAccessAsync(token, context.RequestAborted);
        // Wrong tokens are not remembered: anyone could fill the memory with them.
        if (check.Access == TillAccess.NotRegistered) _known.TryRemove(token, out _);
        else _known[token] = (check, Environment.TickCount64 + (long)Remembered.TotalMilliseconds);
        return check;
    }

    /// <summary>A PC was removed: it is refused from its next request on.</summary>
    public void Forget() => _known.Clear();
}
