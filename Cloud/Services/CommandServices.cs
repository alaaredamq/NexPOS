using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Cloud.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Sync;

namespace Cloud.Services;

/// <summary>
/// Wakes a shop PC that is waiting on a held-open request the moment its owner queues something, so a change made on the
/// phone reaches the shop in about a second instead of at the next poll. In memory on purpose: if the cloud restarts, the shop
/// PC simply asks again (its request ends and is repeated), and the command itself is safe in the database.
/// </summary>
public sealed class CommandBroker
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, TaskCompletionSource> _signals = new();

    /// <summary>Take this BEFORE looking for work, then wait on it: a command queued in between still wakes the waiter.</summary>
    public Task Current(Guid siteId)
    {
        lock (_gate)
        {
            if (!_signals.TryGetValue(siteId, out var signal))
                _signals[siteId] = signal = NewSignal();
            return signal.Task;
        }
    }

    public void Notify(Guid siteId)
    {
        TaskCompletionSource? old;
        lock (_gate)
        {
            _signals.TryGetValue(siteId, out old);
            _signals[siteId] = NewSignal();
        }
        old?.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public static class OwnerTokens
{
    public const string Scheme = "nxo_";
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);

    public static (string Token, string Hash) Generate()
    {
        var token = Scheme + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("owner:" + token)));
}

/// <summary>
/// Who is calling the owner API, resolved from the bearer token. <see cref="Site"/> is the branch this request is about: a branch login's
/// own branch, or the one an admin asked for (<see cref="OwnerAuth.BranchHeader"/>). <see cref="BranchNotFound"/>: the request named a
/// branch this login may not open, answered exactly like a branch that does not exist (<see cref="OwnerAuth.NoSuchBranch"/>).
/// </summary>
public sealed record OwnerPrincipal(OwnerUser User, OwnerSession Session, Client Client, Site? Site, SubscriptionState State, bool BranchNotFound = false)
{
    public bool IsAdmin => User.IsAdmin;

    /// <summary>The branches this login may open, oldest first: every enabled branch for an admin, its own (if enabled) for anyone else.</summary>
    public IEnumerable<Site> Branches => Client.Sites.Where(s => OwnerBranches.MayOpen(User, s)).OrderBy(s => s.BranchNumber).ThenBy(s => s.CreatedAt);
}

public static class OwnerAuth
{
    /// <summary>The branch an admin's request is about (its id). A branch login may send its own; any other branch is "not found".</summary>
    public const string BranchHeader = "X-Coduo-Branch";

    /// <summary>The same answer for a branch of another client, a branch this login may not open and one that never existed.</summary>
    public static IResult NoSuchBranch()
        => Results.Json(new SyncError("not_found", "No such branch."), SyncWire.Json, statusCode: StatusCodes.Status404NotFound);

    /// <summary>What to answer when the request has no branch to work on: the branch it named is not this login's, or there is none yet.</summary>
    public static IResult NoBranch(OwnerPrincipal who)
        => who.BranchNotFound
            ? NoSuchBranch()
            : Results.Json(new SyncError("no_shop", "No shop PC is connected to this account yet."), SyncWire.Json, statusCode: StatusCodes.Status409Conflict);

    public static async Task<OwnerPrincipal?> AuthenticateAsync(HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var header = http.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header["Bearer ".Length..].Trim();
        if (!token.StartsWith(OwnerTokens.Scheme, StringComparison.Ordinal)) return null;

        var hash = OwnerTokens.Hash(token);
        var now = time.GetUtcNow().UtcDateTime;
        var session = await db.OwnerSessions
            .Include(s => s.OwnerUser).ThenInclude(u => u.Client).ThenInclude(c => c.Subscription)
            .Include(s => s.OwnerUser).ThenInclude(u => u.Client).ThenInclude(c => c.Sites)
            .FirstOrDefaultAsync(s => s.TokenHash == hash);

        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= now) return null;
        var user = session.OwnerUser;
        if (!user.IsActive || !user.Client.IsActive) return null;

        var state = SubscriptionRules.Evaluate(user.Client.Subscription, now);
        var mine = user.Client.Sites.Where(s => OwnerBranches.MayOpen(user, s)).OrderBy(s => s.BranchNumber).ThenBy(s => s.CreatedAt).ToList();

        // Which branch: the one asked for, if this login may open it; without a header an admin gets the first branch (what an older phone
        // app, which knows only one, expects) and a branch login its own.
        var asked = http.Request.Headers[BranchHeader].ToString().Trim();
        if (asked.Length > 0)
        {
            var site = Guid.TryParse(asked, out var id) ? mine.FirstOrDefault(s => s.Id == id) : null;
            return new OwnerPrincipal(user, session, user.Client, site, state, BranchNotFound: site is null);
        }
        return new OwnerPrincipal(user, session, user.Client, mine.FirstOrDefault(), state);
    }
}
