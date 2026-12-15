using Cloud.Data;
using Cloud.Services;
using Microsoft.EntityFrameworkCore;
using Sync;

namespace Cloud.Api;

/// <summary>
/// Phone logins managed from the shop PC (Settings &gt; Online &gt; Phone logins), with the PC's device token. Only the shop PC holds the
/// shop key, so only it can make a login whose password also opens the shop's data (<see cref="LoginKey"/>): it sends the salt, the proof
/// and the locked key, never the password. Every call is bound to the device's own branch: a branch PC lists, makes, changes and removes
/// only that branch's logins. It never sees an admin or another branch's login, and anything else it names is "not found".
/// Works whatever the subscription state: it changes who may sign in, not what is synced.
/// </summary>
internal static class DevicePhoneLoginEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/phone-logins", List);
        group.MapPost("/phone-logins", Create);
        group.MapPut("/phone-logins/{id:int}/password", SetPassword);
        group.MapPut("/phone-logins/{id:int}/role", SetRole);
        group.MapDelete("/phone-logins/{id:int}", Remove);
    }

    private static PhoneLoginView View(OwnerUser o) => new(
        o.Id, o.Email, o.DisplayName, OwnerRoles.NameOf(o.Can), o.IsActive, o.UnlocksWithPassword,
        DateTime.SpecifyKind(o.CreatedAt, DateTimeKind.Utc),
        o.LastSignInAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null);

    private static IResult NotFound()
        => SyncEndpoints.Error(StatusCodes.Status404NotFound, "not_found", "That phone login does not exist (any more).");

    private static IResult BadRole()
        => SyncEndpoints.Error(StatusCodes.Status400BadRequest, "bad_role", "The role must be owner, manager or staff.");

    private static bool KnownRole(string? role) => role?.ToLowerInvariant() is OwnerRoles.Owner or OwnerRoles.Manager or OwnerRoles.Staff;

    /// <summary>Runs a rule-checked change; a refusal becomes 400 with its code and sentence.</summary>
    private static async Task<IResult> Try(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (AdminRuleException ex) { return SyncEndpoints.Error(StatusCodes.Status400BadRequest, ex.Code, ex.Message); }
    }

    private static async Task<IResult> List(HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var (device, failure) = await SyncEndpoints.AuthenticateAsync(http, db, time);
        if (failure is not null) return failure;
        var site = device!.Site.Id;
        var logins = await db.OwnerUsers.AsNoTracking().Where(o => o.ClientId == device.Client.Id && o.SiteId == site && !o.IsAdmin)
            .OrderBy(o => o.CreatedAt).ToListAsync();
        return Results.Json(logins.Select(View), SyncWire.Json);
    }

    private static async Task<IResult> Create(
        PhoneLoginCreateRequest body, HttpContext http, ControlDbContext db, TimeProvider time, AdminOperations ops)
    {
        var (device, failure) = await SyncEndpoints.AuthenticateAsync(http, db, time);
        if (failure is not null) return failure;
        if (!KnownRole(body.Role)) return BadRole();
        return await Try(async () =>
        {
            var locked = new LoginKey.Locked(body.Salt, body.Iterations, body.Proof, body.WrappedKey);
            var owner = await ops.AddOwnerLockedAsync(device!.Client.Id, device.Site.Id, body.SignIn, body.DisplayName, body.Role, locked);
            return owner is null ? NotFound() : Results.Json(View(owner), SyncWire.Json, statusCode: StatusCodes.Status201Created);
        });
    }

    private static async Task<IResult> SetPassword(
        int id, PhoneLoginPasswordRequest body, HttpContext http, ControlDbContext db, TimeProvider time, AdminOperations ops)
    {
        var (device, failure) = await SyncEndpoints.AuthenticateAsync(http, db, time);
        if (failure is not null) return failure;
        return await Try(async () =>
        {
            var locked = new LoginKey.Locked(body.Salt, body.Iterations, body.Proof, body.WrappedKey);
            var owner = await ops.SetOwnerLockedPasswordAsync(device!.Client.Id, id, locked, device.Site.Id);
            return owner is null ? NotFound() : Results.Json(View(owner), SyncWire.Json);
        });
    }

    private static async Task<IResult> SetRole(
        int id, PhoneLoginRoleRequest body, HttpContext http, ControlDbContext db, TimeProvider time, AdminOperations ops)
    {
        var (device, failure) = await SyncEndpoints.AuthenticateAsync(http, db, time);
        if (failure is not null) return failure;
        if (!KnownRole(body.Role)) return BadRole();
        var owner = await ops.SetOwnerRoleAsync(device!.Client.Id, id, body.Role, device.Site.Id);
        return owner is null ? NotFound() : Results.Json(View(owner), SyncWire.Json);
    }

    private static async Task<IResult> Remove(int id, HttpContext http, ControlDbContext db, TimeProvider time, AdminOperations ops)
    {
        var (device, failure) = await SyncEndpoints.AuthenticateAsync(http, db, time);
        if (failure is not null) return failure;
        return await ops.RemoveOwnerAsync(device!.Client.Id, id, device.Site.Id) ? Results.NoContent() : NotFound();
    }
}
