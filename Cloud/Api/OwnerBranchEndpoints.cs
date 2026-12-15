using Cloud.Data;
using Cloud.Services;
using Microsoft.EntityFrameworkCore;
using Sync;

namespace Cloud.Api;

/// <summary>
/// Branches, for the owner's phone and website. A branch login sees only its own branch; an admin sees every branch of the client and keeps
/// one locked key per branch (<see cref="OwnerBranchKey"/>), so one sign-in opens them all. The keys are locked on the admin's own device,
/// with its password, after it typed each branch's recovery code: the cloud stores them and cannot open them, and a branch PC never sees
/// them. Every other owner call picks its branch with <see cref="OwnerAuth.BranchHeader"/>.
/// </summary>
internal static class OwnerBranchEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/branches", List);
        group.MapPut("/branches/{id:guid}/key", PutKey);
        group.MapPost("/auth/password", ChangePassword);
    }

    /// <summary>One branch as the owner sees it. <c>WrappedKey</c>: this login's locked key for it, or null when it has none yet.</summary>
    public sealed record BranchView(Guid Id, string Name, int Number, string? Code, DateTime? LastSeenAtUtc, DateTime? LastSyncAtUtc, string? ShopPlan, string? WrappedKey);

    public sealed record BranchKeyRequest(string? WrappedKey);

    public sealed record BranchKeyItem(Guid BranchId, string? WrappedKey);

    /// <summary>
    /// An admin's new password, made on its own phone or website: <c>Proof</c> is the current password's (see <see cref="LoginKey"/>), the
    /// rest the new one's, with every branch key locked again under it. A branch left out loses its key (its recovery code adds it back).
    /// </summary>
    public sealed record ChangePasswordRequest(string? Proof, string? Salt, int Iterations, string? NewProof, BranchKeyItem[]? Keys);

    private static IResult Error(int status, string code, string message)
        => Results.Json(new SyncError(code, message), SyncWire.Json, statusCode: status);

    private static IResult Unauthorized()
        => Error(StatusCodes.Status401Unauthorized, SyncErrorCodes.Unauthorized, "Please sign in again.");

    private static IResult AdminsOnly()
        => Error(StatusCodes.Status403Forbidden, "admin_only", "Only an admin login keeps keys for several branches.");

    private static DateTime? Utc(DateTime? v) => v is null ? null : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc);

    /// <summary>The branches <paramref name="user"/> may open, first branch first, with its key for each. Needs the client's sites loaded.</summary>
    public static async Task<List<BranchView>> ViewsAsync(ControlDbContext db, OwnerUser user)
    {
        var keys = user.IsAdmin
            ? await db.OwnerBranchKeys.AsNoTracking().Where(k => k.OwnerUserId == user.Id).ToDictionaryAsync(k => k.SiteId, k => k.WrappedKey)
            : null;
        return user.Client.Sites.Where(s => OwnerBranches.MayOpen(user, s)).OrderBy(s => s.BranchNumber).ThenBy(s => s.CreatedAt)
            .Select(s => new BranchView(s.Id, s.Name, s.BranchNumber, OwnerBranches.Code(s.BranchNumber), Utc(s.LastSeenAt), Utc(s.LastSyncAt), s.ShopPlan,
                user.IsAdmin ? keys!.GetValueOrDefault(s.Id) : user.UnlocksWithPassword ? user.WrappedKey : null))
            .ToList();
    }

    private static async Task<IResult> List(HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        return Results.Json(new { isAdmin = who.IsAdmin, branches = await ViewsAsync(db, who.User) }, SyncWire.Json);
    }

    /// <summary>
    /// An admin that opened a branch with its recovery code locks that branch's key with its password, on its device, and leaves it here.
    /// Needs a login whose password already opens data (otherwise the device uses <c>/auth/password-unlock</c>, which sets that up).
    /// The cloud cannot check the key itself; the device only sends one that opened the branch's real rows.
    /// </summary>
    private static async Task<IResult> PutKey(Guid id, BranchKeyRequest body, HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        var site = who.Client.Sites.FirstOrDefault(s => s.Id == id);
        if (site is null || !OwnerBranches.MayOpen(who.User, site)) return OwnerAuth.NoSuchBranch();
        if (!who.IsAdmin) return AdminsOnly();
        if (!who.User.UnlocksWithPassword)
            return Error(StatusCodes.Status409Conflict, "needs_password_unlock", "Open one branch with its recovery code first; the app then locks it with your password.");
        var wrapped = body?.WrappedKey ?? "";
        if (!LoginKey.IsWellFormed(who.User.KeySalt, who.User.KeyIterations ?? 0, Convert.ToBase64String(new byte[32]), wrapped))
            return Error(StatusCodes.Status400BadRequest, "bad_key", "The locked key is not in the expected form. Update the app.");

        var row = await db.OwnerBranchKeys.FirstOrDefaultAsync(k => k.OwnerUserId == who.User.Id && k.SiteId == id);
        if (row is null)
            db.OwnerBranchKeys.Add(new OwnerBranchKey { OwnerUserId = who.User.Id, SiteId = id, WrappedKey = wrapped, CreatedAt = time.GetUtcNow().UtcDateTime });
        else
            row.WrappedKey = wrapped;
        db.ClientEvents.Add(new ClientEvent { ClientId = who.Client.Id, At = time.GetUtcNow().UtcDateTime, Text = $"[{site.Name}] Admin {who.User.Email} added this branch to their login." });
        await db.SaveChangesAsync();
        return Results.Json(new { branchId = id }, SyncWire.Json);
    }

    /// <summary>
    /// An admin changes its password on its own phone or website, never at a branch PC: the device locks every branch key again with the new
    /// password and sends them with the current password's proof. Other signed-in devices are signed out; this one stays. A branch login's
    /// password is set on its branch's PC instead.
    /// </summary>
    private static async Task<IResult> ChangePassword(ChangePasswordRequest body, HttpContext http, ControlDbContext db, TimeProvider time, LoginThrottle throttle)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        if (!who.IsAdmin)
            return Error(StatusCodes.Status403Forbidden, "password_on_shop_pc", "This login's password is set on the shop PC: Settings, Online, Phone logins.");
        if (!who.User.UnlocksWithPassword)
            return Error(StatusCodes.Status409Conflict, "needs_password_unlock", "Open one branch with its recovery code first.");

        var throttleKey = "owner:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (throttle.IsBlocked(throttleKey))
            return Error(StatusCodes.Status429TooManyRequests, SyncErrorCodes.RateLimited, "Too many attempts. Try again in a few minutes.");
        if (string.IsNullOrEmpty(body?.Proof) || !PasswordHasher.Verify(body.Proof, who.User.PasswordHash))
        {
            throttle.RecordFailure(throttleKey);
            return Error(StatusCodes.Status403Forbidden, "wrong_password", "That is not this login's password.");
        }

        var keys = body.Keys ?? [];
        var allowed = who.Branches.Select(s => s.Id).ToHashSet();
        if (keys.Any(k => !allowed.Contains(k.BranchId)) || keys.Select(k => k.BranchId).Distinct().Count() != keys.Length)
            return OwnerAuth.NoSuchBranch();
        // Each key must be locked with the new salt and count; a proof check that needs no key uses a stand-in.
        var anyKey = keys.FirstOrDefault()?.WrappedKey;
        if (!LoginKey.IsWellFormed(body.Salt, body.Iterations, body.NewProof, anyKey ?? "e1." + Convert.ToBase64String(new byte[60]))
            || keys.Any(k => !LoginKey.IsWellFormed(body.Salt, body.Iterations, body.NewProof, k.WrappedKey)))
            return Error(StatusCodes.Status400BadRequest, "bad_key", "The locked keys are not in the expected form. Update the app.");

        throttle.Reset(throttleKey);
        var now = time.GetUtcNow().UtcDateTime;
        var user = await db.OwnerUsers.FirstAsync(u => u.Id == who.User.Id);
        user.PasswordHash = PasswordHasher.Hash(body.NewProof!);
        user.KeySalt = body.Salt;
        user.KeyIterations = body.Iterations;
        user.WrappedKey = null;
        await db.OwnerBranchKeys.Where(k => k.OwnerUserId == user.Id).ExecuteDeleteAsync();
        foreach (var k in keys)
            db.OwnerBranchKeys.Add(new OwnerBranchKey { OwnerUserId = user.Id, SiteId = k.BranchId, WrappedKey = k.WrappedKey!, CreatedAt = now });
        foreach (var s in await db.OwnerSessions.Where(s => s.OwnerUserId == user.Id && s.RevokedAt == null && s.Id != who.Session.Id).ToListAsync())
            s.RevokedAt = now;
        db.ClientEvents.Add(new ClientEvent { ClientId = who.Client.Id, At = now, Text = $"Admin {user.Email} changed their password ({keys.Length} branch key{(keys.Length == 1 ? "" : "s")} locked again)." });
        await db.SaveChangesAsync();
        return Results.Json(new { branches = keys.Length }, SyncWire.Json);
    }
}
