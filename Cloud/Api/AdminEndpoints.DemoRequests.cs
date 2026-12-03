using Cloud.Data;
using Cloud.Services;
using Microsoft.EntityFrameworkCore;
using Sync;

namespace Cloud.Api;

/// <summary>
/// Demo requests: the slip at the bottom of the landing page posts here without signing in, and the provider follows them up
/// from the console. The console polls the list; <c>unseen</c> is what its rail badge and desktop notification count.
/// </summary>
public static partial class AdminEndpoints
{
    /// <summary>The address the landing page posts to. Anyone may call it, a few times per address per few minutes.</summary>
    public const string DemoRequestPath = "/api/demo-requests";

    /// <summary>The plans the landing page's coupons name; anything else is dropped rather than stored.</summary>
    private static readonly string[] DemoPlans = ["Basic", "Pro", "Online"];

    private static void MapDemoRequests(IEndpointRouteBuilder app, RouteGroupBuilder g)
    {
        app.MapPost(DemoRequestPath, AskForDemo).AllowAnonymous();

        var d = g.MapGroup("/demo-requests");
        d.MapGet("", ListDemoRequests);
        d.MapPost("/seen", SeeDemoRequests);
        d.MapPut("/{id:int}", UpdateDemoRequest);
        d.MapDelete("/{id:int}", DeleteDemoRequest);
        d.MapPost("/test-email", SendDemoTestEmail);
    }

    /// <summary><c>Website</c> is a field people never see; a bot that fills it is told "thanks" and nothing is stored.</summary>
    public sealed record DemoAskRequest(string? Name, string? Phone, string? Business, string? Plan, string? Website);

    /// <summary>
    /// The page's script sends JSON and shows the answer on the slip. With scripting off the browser posts the form itself; that
    /// is accepted too, and answered by going back to the page (<c>?demo=sent</c> or <c>?demo=failed</c>).
    /// </summary>
    private static async Task<IResult> AskForDemo(HttpContext http, ControlDbContext db, TimeProvider time, MenuOrderThrottle throttle, DemoAlerts alerts,
        ILoggerFactory logs)
    {
        DemoAskRequest? body = null;
        var isForm = http.Request.HasFormContentType;
        try
        {
            if (isForm)
            {
                var f = await http.Request.ReadFormAsync();
                body = new DemoAskRequest(f["name"], f["phone"], f["business"], f["plan"], f["website"]);
            }
            else if (http.Request.HasJsonContentType()) body = await http.Request.ReadFromJsonAsync<DemoAskRequest>(SyncWire.Json);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException or BadHttpRequestException) { }

        var answer = await TakeDemoRequest(body, http, db, time, throttle, alerts, logs);
        if (!isForm) return answer;
        var ok = answer is IStatusCodeHttpResult { StatusCode: StatusCodes.Status201Created };
        return Results.Redirect("/?demo=" + (ok ? "sent" : "failed") + "#contact");
    }

    private static async Task<IResult> TakeDemoRequest(DemoAskRequest? body, HttpContext http, ControlDbContext db, TimeProvider time,
        MenuOrderThrottle throttle, DemoAlerts alerts, ILoggerFactory logs)
    {
        if (body is null) return Refused("empty", "Write what you sell and a phone number.");
        if (!string.IsNullOrWhiteSpace(body.Website)) return Json(new { ok = true }, StatusCodes.Status201Created);

        var business = MenuRules.Clean(body.Business, 300);
        if (business is null) return Refused("business_required", "Write what you sell, and where.");
        var phone = MenuRules.Clean(body.Phone, 30);
        if (phone is null) return Refused("phone_required", "Write a phone number, so we can call you back.");
        if (!MenuContact.IsPhone(phone)) return Refused("bad_phone", "That phone number does not look right.");
        var name = MenuRules.Clean(body.Name, 80);
        var plan = DemoPlans.FirstOrDefault(p => p.Equals(body.Plan?.Trim(), StringComparison.OrdinalIgnoreCase));

        var who = "demo|" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (!throttle.TryTake(who))
            return Error(StatusCodes.Status429TooManyRequests, SyncErrorCodes.RateLimited, "We already have your request. Wait a few minutes before sending another.");

        var request = new DemoRequest { Name = name, Phone = phone, Business = business, Plan = plan, CreatedAt = time.GetUtcNow().UtcDateTime };
        db.DemoRequests.Add(request);
        await db.SaveChangesAsync();
        logs.CreateLogger("Cloud.DemoRequests").LogInformation("Demo request {Id} received", request.Id);
        alerts.Enqueue(request.Id);
        return Json(new { ok = true }, StatusCodes.Status201Created);
    }

    private static object DemoView(DemoRequest r) => new
    {
        id = r.Id, name = r.Name, phone = r.Phone, business = r.Business, plan = r.Plan,
        phoneLink = MenuContact.PhoneLink(r.Phone),
        whatsAppLink = MenuContact.WhatsAppLink(r.Phone, $"Hello{(r.Name is null ? "" : " " + r.Name)}, this is Coduo POS. You asked for a demo."),
        createdAtUtc = r.CreatedAt, seenAtUtc = r.SeenAt, doneAtUtc = r.DoneAt,
    };

    /// <summary>
    /// Newest first. <c>show</c>: open (default: not handled yet), done, all. <c>unseen</c> counts the ones no one has opened,
    /// whatever <c>show</c> says, and <c>latestId</c> is the newest request's id, so a poller can tell when one arrives.
    /// <c>email</c> says whether each new request is also emailed, and to whom.
    /// </summary>
    private static async Task<IResult> ListDemoRequests(ControlDbContext db, DemoAlerts alerts, string? show)
    {
        IQueryable<DemoRequest> rows = db.DemoRequests.AsNoTracking();
        rows = show switch
        {
            "all" => rows,
            "done" => rows.Where(r => r.DoneAt != null),
            _ => rows.Where(r => r.DoneAt == null),
        };
        var items = await rows.OrderByDescending(r => r.Id).Take(500).ToListAsync();
        var unseen = await db.DemoRequests.CountAsync(r => r.SeenAt == null);
        var latestId = await db.DemoRequests.MaxAsync(r => (int?)r.Id) ?? 0;
        return Json(new { unseen, latestId, email = new { on = alerts.IsOn, to = alerts.Recipients }, items = items.Select(DemoView) });
    }

    /// <summary>Sends a sample alert now and says what the mail server answered, so the settings can be checked from the console.</summary>
    private static async Task<IResult> SendDemoTestEmail(DemoAlerts alerts, ILoggerFactory logs, CancellationToken cancel)
    {
        if (!alerts.IsOn)
            return Error(StatusCodes.Status409Conflict, "email_off",
                "Email alerts are off. Set Cloud:Mail (the account to send from) and Cloud:DemoAlertEmails (who gets them) in cloud.settings.json, then restart the site.");
        try
        {
            return Json(new { sentTo = await alerts.SendTestAsync(cancel) });
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            logs.CreateLogger("Cloud.DemoRequests").LogWarning(e, "The test email could not be sent");
            var why = e.InnerException is { } inner ? $"{e.Message} ({inner.Message})" : e.Message;
            return Error(StatusCodes.Status502BadGateway, "email_failed", "The mail server refused the email: " + why);
        }
    }

    /// <summary>Marks every request seen (the console calls this when the page is opened), which clears the badge.</summary>
    private static async Task<IResult> SeeDemoRequests(ControlDbContext db, TimeProvider time)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var fresh = await db.DemoRequests.Where(r => r.SeenAt == null).ToListAsync();
        foreach (var r in fresh) r.SeenAt = now;
        await db.SaveChangesAsync();
        return Json(new { seen = fresh.Count });
    }

    public sealed record DemoUpdateRequest(bool Done);

    /// <summary>Marks a request handled (called back, demo given), or open again.</summary>
    private static async Task<IResult> UpdateDemoRequest(int id, DemoUpdateRequest body, ControlDbContext db, TimeProvider time)
    {
        var r = await db.DemoRequests.FindAsync(id);
        if (r is null) return NotFound("That demo request");
        var now = time.GetUtcNow().UtcDateTime;
        r.SeenAt ??= now;
        r.DoneAt = body.Done ? r.DoneAt ?? now : null;
        await db.SaveChangesAsync();
        return Json(DemoView(r));
    }

    private static async Task<IResult> DeleteDemoRequest(int id, ControlDbContext db)
    {
        var r = await db.DemoRequests.FindAsync(id);
        if (r is null) return NotFound("That demo request");
        db.DemoRequests.Remove(r);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }
}
