using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Microsoft.EntityFrameworkCore;
using Sync;

namespace Cloud.Api;

/// <summary>
/// What the owner's phone talks to. Signs in with a cloud account (never a till PIN), and every call is bound to that
/// account's one client: there is no id in any route that could name another client's shop.
/// Changes are never written to shop data here; they are queued for the shop PC (see <see cref="DeviceCommandEndpoints"/>).
/// </summary>
public static class OwnerEndpoints
{
    private const int MaxPayloadChars = 64 * 1024;

    /// <summary>Each owner action and the command it queues. The body is passed to the shop PC untouched; the shop PC judges it.</summary>
    private static readonly (string Route, string Type)[] Actions =
    [
        ("/customers", "customer.create"),
        ("/suppliers", "supplier.create"),
        ("/products", "product.create"),
        ("/product-edits", "product.update"),
        ("/stock-changes", "stock.adjust"),
    ];

    public static void MapOwnerApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/owner/v1").AllowAnonymous();
        group.MapPost("/auth/prelogin", PreLogin);
        group.MapPost("/auth/login", Login);
        group.MapPost("/auth/logout", Logout);
        group.MapPost("/auth/password-unlock", SwitchToPasswordUnlock);
        group.MapGet("/me", Me);
        OwnerReadEndpoints.Map(group);
        OwnerBranchEndpoints.Map(group);

        foreach (var (route, type) in Actions)
        {
            var commandType = type;
            group.MapPost(route, (HttpContext http, JsonElement body, ControlDbContext db, TimeProvider time, CommandBroker broker)
                => Enqueue(commandType, http, body, db, time, broker));
        }

        group.MapGet("/commands", ListCommands);
        group.MapGet("/commands/{id:guid}", GetCommand);
        group.MapDelete("/commands/{id:guid}", Discard);
    }

    /// <summary>
    /// <c>Password</c> for a login made in the console; <c>Proof</c> (see <see cref="LoginKey"/>) for one whose password unlocks the shop's
    /// data, so the cloud never sees that password. <see cref="PreLogin"/> says which one a login wants.
    /// </summary>
    public sealed record LoginRequest(string? Email, string? Password, string? Proof = null);

    public sealed record PreLoginRequest(string? Email);

    /// <summary>
    /// A signed-in console-made login's phone, which just opened the shop's data with the recovery code, locking that key with the
    /// login's own password (see <see cref="LoginKey"/>). <c>Password</c> is the one it signed in with, checked again here.
    /// </summary>
    public sealed record PasswordUnlockRequest(string? Password, string? Salt, int Iterations, string? Proof, string? WrappedKey);

    public sealed record OwnerCommandView(
        Guid Id, string Type, string Status, string RequestedBy, DateTime CreatedAtUtc, DateTime? CompletedAtUtc,
        string? Code, string? Message, JsonElement? Data, JsonElement Payload);

    private static IResult Error(int status, string code, string message)
        => Results.Json(new SyncError(code, message), SyncWire.Json, statusCode: status);

    private static IResult Unauthorized()
        => Error(StatusCodes.Status401Unauthorized, SyncErrorCodes.Unauthorized, "Please sign in again.");

    // ---- sign in ----

    private static readonly Lazy<string> DummyHash = new(() => PasswordHasher.Hash("not-a-real-password"));

    /// <summary>Per process: makes the made-up salt for an unknown sign-in name stable between calls, but not computable from outside.</summary>
    private static readonly byte[] FakeSaltSecret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// What the device must do with the password before <see cref="Login"/>: <c>pbkdf2-sha256</c> with this salt and count (send a proof,
    /// get the locked shop key back), or <c>none</c> (a console-made login: send the password; the data then needs the recovery code).
    /// An unknown name gets a made-up salt, so this cannot be used to find out which names have a login.
    /// </summary>
    private static async Task<IResult> PreLogin(PreLoginRequest request, ControlDbContext db)
    {
        var user = await OwnerSignIn.FindAsync(db.OwnerUsers.AsNoTracking(), request?.Email);
        if (user is { UnlocksWithPassword: true })
            return Results.Json(new { kdf = LoginKey.Kdf, salt = user.KeySalt, iterations = user.KeyIterations }, SyncWire.Json);
        if (user is not null)
            return Results.Json(new { kdf = "none", salt = (string?)null, iterations = 0 }, SyncWire.Json);

        var name = OwnerSignIn.Normalize(request?.Email)?.Value ?? (request?.Email ?? "").Trim().ToLowerInvariant();
        var fake = System.Security.Cryptography.HMACSHA256.HashData(FakeSaltSecret, System.Text.Encoding.UTF8.GetBytes(name))[..LoginKey.SaltBytes];
        return Results.Json(new { kdf = LoginKey.Kdf, salt = Convert.ToBase64String(fake), iterations = LoginKey.DefaultIterations }, SyncWire.Json);
    }

    private static async Task<IResult> Login(
        LoginRequest request, HttpContext http, ControlDbContext db, TimeProvider time, LoginThrottle throttle)
    {
        var key = "owner:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (throttle.IsBlocked(key))
            return Error(StatusCodes.Status429TooManyRequests, SyncErrorCodes.RateLimited, "Too many attempts. Try again in a few minutes.");

        // "email" carries whatever the login signs in with: an email, a phone number or a username (see OwnerSignIn).
        var user = await OwnerSignIn.FindAsync(db.OwnerUsers.Include(u => u.Client).ThenInclude(c => c.Sites), request?.Email);

        // A login whose password unlocks the shop's data is checked against the device's proof; the password itself is refused, so a
        // device that sent it (an old app) cannot sign in and then not be able to open anything. Other logins send the password.
        var secret = (user?.UnlocksWithPassword == true ? request?.Proof : request?.Password) ?? "";

        // Verify against a dummy hash when the account is unknown, so a wrong name and a wrong password take the same time.
        var ok = PasswordHasher.Verify(secret, user?.PasswordHash ?? DummyHash.Value) && user is not null && secret.Length > 0;
        if (!ok || !user!.IsActive || !user.Client.IsActive)
        {
            throttle.RecordFailure(key);
            return Error(StatusCodes.Status401Unauthorized, "invalid_credentials", "The sign-in name or password is not right.");
        }

        throttle.Reset(key);
        var now = time.GetUtcNow().UtcDateTime;
        var (token, hash) = OwnerTokens.Generate();
        db.OwnerSessions.Add(new OwnerSession
        {
            OwnerUserId = user.Id, TokenHash = hash, CreatedAt = now, ExpiresAt = now + OwnerTokens.SessionLifetime,
        });
        user.LastSignInAt = now;
        await db.SaveChangesAsync();

        // A branch login sees its own branch and nothing of the others, not even their names; an admin sees them all, with the key it locked
        // for each (null for a branch it has not added yet: it types that branch's recovery code once).
        var branches = await OwnerBranchEndpoints.ViewsAsync(db, user);
        var site = branches.FirstOrDefault();
        // An older phone app knows one shop: it gets the first branch, with its key when this login has one.
        var wrapped = site?.WrappedKey;
        return Results.Json(new
        {
            token,
            expiresAtUtc = now + OwnerTokens.SessionLifetime,
            displayName = user.DisplayName,
            permissions = user.Permissions,
            role = OwnerRoles.NameOf(user.Can),
            clientName = user.Client.Name,
            siteName = site?.Name,
            hasTill = HasTill(user, user.Client),
            isAdmin = user.IsAdmin,
            branches,
            // "password": open wrappedKey with the password on the device. "recovery_code": ask for the code as before.
            unlock = user.UnlocksWithPassword && wrapped is not null ? "password" : "recovery_code",
            wrappedKey = user.UnlocksWithPassword ? wrapped : null,
        }, SyncWire.Json);
    }

    /// <summary>
    /// Whether a shop PC has ever reached the cloud for this shop. A shop with none uses only the online menu (no POS), so the owner
    /// website opens the menu editor for it instead of asking for a recovery code it does not have.
    /// </summary>
    private static bool HasTill(OwnerUser user, Client client)
        => client.Sites.Any(s => OwnerBranches.MayOpen(user, s) && (s.LastSeenAt != null || s.LastSyncAt != null));

    /// <summary>
    /// Turns a console-made login into one whose password opens the shop's data, from the phone that just unlocked it with the recovery
    /// code. The password must be the login's, and the proof must be the one that password makes with that salt: the cloud recomputes
    /// it, so the login cannot end up with a proof its password does not produce. The locked key itself the cloud cannot check (it
    /// cannot open it); the phone only sends a key that opened the shop's real rows.
    /// </summary>
    private static async Task<IResult> SwitchToPasswordUnlock(
        PasswordUnlockRequest request, HttpContext http, ControlDbContext db, TimeProvider time, LoginThrottle throttle, AdminOperations ops)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        if (who.User.UnlocksWithPassword)
            return Error(StatusCodes.Status409Conflict, "already_password", "This login already opens the shop's data with its password.");

        var key = "owner:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (throttle.IsBlocked(key))
            return Error(StatusCodes.Status429TooManyRequests, SyncErrorCodes.RateLimited, "Too many attempts. Try again in a few minutes.");
        var password = request?.Password ?? "";
        if (password.Length == 0 || !PasswordHasher.Verify(password, who.User.PasswordHash))
        {
            throttle.RecordFailure(key);
            // 403, not 401: the session is fine, only this password is not the login's
            return Error(StatusCodes.Status403Forbidden, "wrong_password", "That is not this login's password.");
        }

        var locked = new LoginKey.Locked(request!.Salt ?? "", request.Iterations, request.Proof ?? "", request.WrappedKey ?? "");
        if (!LoginKey.IsWellFormed(locked.Salt, locked.Iterations, locked.Proof, locked.WrappedKey))
            return Error(StatusCodes.Status400BadRequest, "bad_key", "The locked key is not in the expected form. Update the app.");
        var expected = await Task.Run(() => LoginKey.Proof(password, locked.Salt, locked.Iterations));
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Convert.FromBase64String(expected), Convert.FromBase64String(locked.Proof)))
            return Error(StatusCodes.Status400BadRequest, "bad_proof", "The proof does not match the password. Update the app.");

        // An admin locks the key of the branch it just opened (the one this request is about); its other branches follow the same way.
        if (who.IsAdmin && who.Site is null) return OwnerAuth.NoBranch(who);
        await ops.SwitchOwnerToPasswordUnlockAsync(who.Client.Id, who.User.Id, locked, who.IsAdmin ? who.Site!.Id : null);
        return Results.Json(new { unlock = "password" }, SyncWire.Json);
    }

    private static async Task<IResult> Logout(HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        var session = await db.OwnerSessions.FirstAsync(s => s.Id == who.Session.Id);
        session.RevokedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        if (who.BranchNotFound) return OwnerAuth.NoSuchBranch();
        return Results.Json(MeView(who), SyncWire.Json);
    }

    /// <summary>Who is signed in, and the state of the branch they are looking at.</summary>
    internal static object MeView(OwnerPrincipal who)
        => new
        {
            isAdmin = who.IsAdmin,
            branchId = who.Site?.Id,
            branchCode = who.Site is null ? null : OwnerBranches.Code(who.Site.BranchNumber),
            displayName = who.User.DisplayName,
            permissions = who.User.Permissions,
            role = OwnerRoles.NameOf(who.User.Can),
            email = who.User.Email,
            clientName = who.Client.Name,
            siteName = who.Site?.Name,
            subscription = who.State.ToString(),
            expiresAtUtc = Utc(who.Client.Subscription?.ExpiresAt),
            shopLastSeenUtc = Utc(who.Site?.LastSeenAt),
            shopLastSyncUtc = Utc(who.Site?.LastSyncAt),
            // Basic or Pro; null until the shop PC runs a version that reports it (then show everything, as before).
            shopPlan = who.Site?.ShopPlan,
            hasTill = HasTill(who.User, who.Client),
            unlock = who.User.UnlocksWithPassword ? "password" : "recovery_code",
        };

    /// <summary>The database hands dates back without a kind; marked UTC they are sent with a Z, so a phone in another time zone reads them right.</summary>
    private static DateTime? Utc(DateTime? v) => v is null ? null : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc);

    // ---- changes ----

    private static async Task<IResult> Enqueue(
        string type, HttpContext http, JsonElement body, ControlDbContext db, TimeProvider time, CommandBroker broker)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        if (who.Site is null) return OwnerAuth.NoBranch(who);
        if (!SubscriptionRules.AllowsSync(who.State))
            return Error(StatusCodes.Status402PaymentRequired, SyncErrorCodes.SubscriptionInactive,
                "The online plan is not active, so changes cannot be sent to the shop. Contact your provider.");

        // What this login may ask the shop to do. Checked here, before anything is queued, because the shop PC cannot tell phones apart:
        // every sealed change looks the same to it.
        var needed = OwnerRoles.NeededFor(type);
        if (!who.User.Can.HasFlag(needed))
            return Error(StatusCodes.Status403Forbidden, "forbidden", "This login is not allowed to make that change.");

        var key = http.Request.Headers["Idempotency-Key"].ToString().Trim();
        if (key.Length is < 8 or > 100)
            return Error(StatusCodes.Status400BadRequest, "idempotency_key_required",
                "Send an Idempotency-Key header of 8 to 100 characters, new for each change and reused when you retry it.");

        if (body.ValueKind != JsonValueKind.Object)
            return Error(StatusCodes.Status400BadRequest, CommandErrorCodes.BadPayload, "The body must be a JSON object.");
        var raw = body.GetRawText();
        if (raw.Length > MaxPayloadChars)
            return Error(StatusCodes.Status413PayloadTooLarge, CommandErrorCodes.BadPayload, "That request is too large.");

        var site = who.Site;
        var existing = await db.SiteCommands.FirstOrDefaultAsync(c => c.SiteId == site.Id && c.IdempotencyKey == key);
        if (existing is not null) return Results.Json(ToView(existing), SyncWire.Json, statusCode: StatusCodes.Status200OK);

        var command = new SiteCommand
        {
            Id = Guid.NewGuid(),
            SiteId = site.Id,
            Type = type,
            PayloadJson = raw,
            IdempotencyKey = key,
            OwnerUserId = who.User.Id,
            RequestedBy = who.User.DisplayName,
            Status = CommandStatus.Queued,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        };
        db.SiteCommands.Add(command);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Two requests with the same key raced: the other one won, so hand back its command.
            db.ChangeTracker.Clear();
            var winner = await db.SiteCommands.FirstOrDefaultAsync(c => c.SiteId == site.Id && c.IdempotencyKey == key);
            if (winner is not null) return Results.Json(ToView(winner), SyncWire.Json, statusCode: StatusCodes.Status200OK);
            throw;
        }

        broker.Notify(site.Id);
        return Results.Json(ToView(command), SyncWire.Json, statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> ListCommands(HttpContext http, ControlDbContext db, TimeProvider time, int? limit)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        if (who.BranchNotFound) return OwnerAuth.NoSuchBranch();
        if (who.Site is null) return Results.Json(Array.Empty<OwnerCommandView>(), SyncWire.Json);

        var take = Math.Clamp(limit ?? 50, 1, 200);
        var everyone = who.User.Can == OwnerPermissions.All; // staff see only the changes they made themselves
        var mine = who.User.Id;
        var rows = await db.SiteCommands.Where(c => c.SiteId == who.Site.Id && (everyone || c.OwnerUserId == mine))
            .OrderByDescending(c => c.CreatedAt).Take(take).ToListAsync();
        return Results.Json(rows.Select(ToView), SyncWire.Json);
    }

    private static async Task<IResult> GetCommand(Guid id, HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        var siteId = who.Site?.Id;
        var everyone = who.User.Can == OwnerPermissions.All;
        var mine = who.User.Id;
        var command = siteId is null ? null : await db.SiteCommands.FirstOrDefaultAsync(c => c.Id == id && c.SiteId == siteId && (everyone || c.OwnerUserId == mine));
        return command is null
            ? Error(StatusCodes.Status404NotFound, "not_found", "No such change.")
            : Results.Json(ToView(command), SyncWire.Json);
    }

    private static async Task<IResult> Discard(Guid id, HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null) return Unauthorized();
        var siteId = who.Site?.Id;
        var everyone = who.User.Can == OwnerPermissions.All;
        var mine = who.User.Id;
        var command = siteId is null ? null : await db.SiteCommands.FirstOrDefaultAsync(c => c.Id == id && c.SiteId == siteId && (everyone || c.OwnerUserId == mine));
        if (command is null) return Error(StatusCodes.Status404NotFound, "not_found", "No such change.");

        // Only before the shop PC has taken it. After that it may already be applied, and withdrawing it would be a lie.
        if (command.Status != CommandStatus.Queued)
            return Error(StatusCodes.Status409Conflict, "already_sent", "The shop PC already has this change, so it can no longer be withdrawn.");

        command.Status = CommandStatus.Discarded;
        command.CompletedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();
        return Results.Json(ToView(command), SyncWire.Json);
    }

    private static OwnerCommandView ToView(SiteCommand c) => new(
        c.Id, c.Type, c.Status.ToString().ToLowerInvariant(), c.RequestedBy,
        DateTime.SpecifyKind(c.CreatedAt, DateTimeKind.Utc),
        c.CompletedAt is null ? null : DateTime.SpecifyKind(c.CompletedAt.Value, DateTimeKind.Utc),
        c.ResultCode, c.ResultMessage,
        string.IsNullOrEmpty(c.ResultDataJson) ? null : JsonDocument.Parse(c.ResultDataJson).RootElement.Clone(),
        JsonDocument.Parse(c.PayloadJson).RootElement.Clone());
}
