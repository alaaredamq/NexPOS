using System.Collections.Concurrent;
using Core.Entities.Configuration;
using Core.Entities.Users;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Web.Helpers;

namespace Web.Services;

/// <summary>What a signed-in user may do right now: their current role and that role's grants.</summary>
public sealed record UserAccess(int RoleId, string RoleName, string[] Permissions);

/// <summary>A role as the Users page shows it. <see cref="UserCount"/> drives the "in use" warning on delete.</summary>
public sealed record RoleSummary(
    int Id,
    string Name,
    string? Description,
    bool IsSystemRole,
    bool IsSuperAdmin,
    int UserCount,
    string[] Permissions,
    DateTime CreatedAt);

public sealed record RoleResult(bool Success, string? Error = null, int? RoleId = null, string? Code = null)
{
    public static RoleResult Ok(int roleId) => new(true, null, roleId);
    /// <param name="error">The English sentence the Razor page shows.</param>
    /// <param name="code">Stable machine string (<see cref="RoleErrors"/>) for the JSON API; the Razor page only shows <paramref name="error"/>.</param>
    public static RoleResult Fail(string error, string? code = null) => new(false, error, null, code);
}

/// <summary>
/// Per-user access snapshots shared by every request. Entries expire on their own, and any change to a role or
/// to who holds it clears the lot - so an edit on the Users page reaches people who are already signed in
/// on their next request instead of at their next sign-in.
/// </summary>
public sealed class AccessCache
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<int, (UserAccess? Access, DateTime LoadedUtc)> _entries = new();

    public bool TryGet(int userId, out UserAccess? access)
    {
        if (_entries.TryGetValue(userId, out var entry) && DateTime.UtcNow - entry.LoadedUtc < MaxAge)
        {
            access = entry.Access;
            return true;
        }

        access = null;
        return false;
    }

    public void Set(int userId, UserAccess? access) => _entries[userId] = (access, DateTime.UtcNow);

    public void Clear() => _entries.Clear();
}

/// <summary>Stable codes of a refused role change (<see cref="RoleResult.Code"/>); the JSON API turns them into localized messages.</summary>
public static class RoleErrors
{
    public const string NotFound = "role_not_found";
    public const string SuperAdminLocked = "role_super_admin_locked";
    public const string SystemRole = "role_system";
    public const string InUse = "role_in_use";
    public const string NameRequired = "role_name_required";
    public const string NameTooLong = "role_name_too_long";
    public const string NameTaken = "role_name_taken";
    /// <summary>The role holds, or would hold, a permission the person making the change does not hold themselves.</summary>
    public const string BeyondOwnAccess = "role_beyond_own_access";
}

public interface IRoleAccessService
{
    /// <summary>Startup: makes sure every code-defined permission has a row, and seeds the default grants once.</summary>
    Task EnsureCatalogAsync();

    /// <summary>Null when the user no longer exists or is disabled.</summary>
    Task<UserAccess?> GetUserAccessAsync(int userId);

    Task<List<RoleSummary>> ListAsync();
    Task<RoleSummary?> GetAsync(int roleId);

    /// <param name="actorId">
    /// The user making the change. When given, they can only hand out what they hold: a role may grant only permissions the actor holds,
    /// and a role that grants more than that can be neither edited nor deleted by them. Null (startup, tests) means no such limit.
    /// </param>
    Task<RoleResult> CreateAsync(string? name, string? description, IEnumerable<string>? permissions, int? actorId = null);
    /// <inheritdoc cref="CreateAsync" path="/param[@name='actorId']"/>
    Task<RoleResult> UpdateAsync(int roleId, string? name, string? description, IEnumerable<string>? permissions, int? actorId = null);
    /// <inheritdoc cref="CreateAsync" path="/param[@name='actorId']"/>
    Task<RoleResult> DeleteAsync(int roleId, int? actorId = null);

    /// <summary>The permissions <paramref name="userId"/> holds right now, so may hand out (every one for SuperAdmin). Empty for an unknown or disabled user.</summary>
    Task<IReadOnlySet<string>> HeldByAsync(int userId);

    /// <summary>Whether every permission of the role is held by <paramref name="actorId"/>: only then may they give the role to someone. False for an unknown role.</summary>
    Task<bool> CanHandOutRoleAsync(int actorId, int roleId);

    /// <summary>
    /// Whether <paramref name="actorId"/> may change, disable, reset the PIN of or delete <paramref name="userId"/>: the user's role must not grant
    /// anything the actor does not hold. True for an unknown user (the caller answers "not found").
    /// </summary>
    Task<bool> CanManageUserAsync(int actorId, int userId);

    /// <summary>Call after changing a user's role or active flag so open sessions pick it up.</summary>
    void InvalidateAccess();
}

public class RoleAccessService : IRoleAccessService
{
    private const string DefaultsSeededMarker = "RoleDefaultsSeeded";
    private const int MaxNameLength = 100;

    private readonly ErpDbContext _db;
    private readonly AccessCache _cache;

    public RoleAccessService(ErpDbContext db, AccessCache cache)
    {
        _db = db;
        _cache = cache;
    }

    private static bool IsSuperAdmin(string roleName, bool isSystemRole)
        => isSystemRole && string.Equals(roleName, PermissionHelper.Roles.SuperAdmin, StringComparison.OrdinalIgnoreCase);

    public void InvalidateAccess() => _cache.Clear();

    public async Task EnsureCatalogAsync()
    {
        var catalog = PermissionHelper.Permissions.All;
        var permissions = await _db.Permissions.Where(p => catalog.Contains(p.Name)).ToDictionaryAsync(p => p.Name);

        foreach (var name in catalog.Where(n => !permissions.ContainsKey(n)))
        {
            var dot = name.IndexOf('.');
            var category = dot > 0 ? name[..dot] : name;
            var action = dot > 0 ? name[(dot + 1)..] : "Access";
            var permission = new Permission(name, category, action, $"{category}: {action}");
            _db.Permissions.Add(permission);
            permissions[name] = permission;
        }
        await _db.SaveChangesAsync();

        await GrantEverythingToSuperAdminAsync(permissions);

        // The built-in roles used to get their grants from a dictionary in code. Copy that into the database
        // exactly once; after that the Users page owns them (re-seeding would undo every edit on restart).
        if (await _db.AppSettings.AnyAsync(s => s.Name == DefaultsSeededMarker))
        {
            await GrantAddedLaterAsync(permissions);
            return;
        }

        var defaultRoleNames = PermissionHelper.DefaultRolePermissions.Keys.ToArray();
        var roles = await _db.Roles.Where(r => defaultRoleNames.Contains(r.Name)).ToListAsync();
        var roleIds = roles.Select(r => r.Id).ToList();
        var existing = (await _db.RolePermissions
                .Where(rp => roleIds.Contains(rp.RoleId))
                .Select(rp => new { rp.RoleId, rp.PermissionId })
                .ToListAsync())
            .Select(x => (x.RoleId, x.PermissionId))
            .ToHashSet();

        foreach (var role in roles)
        {
            foreach (var name in PermissionHelper.Permissions.Normalize(PermissionHelper.DefaultRolePermissions[role.Name]))
            {
                if (existing.Add((role.Id, permissions[name].Id)))
                    _db.RolePermissions.Add(new RolePermission(role.Id, permissions[name].Id));
            }
        }

        _db.AppSettings.Add(new AppSetting(DefaultsSeededMarker, "true",
            "Built-in roles have been given their default permissions; the Users page manages them from here on.", "bool"));
        // A fresh install got everything above, the permissions added later included.
        foreach (var (marker, _) in AddedLater)
            _db.AppSettings.Add(new AppSetting(marker, "true", "Added-later permissions given to the built-in roles.", "bool"));
        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Permissions of a feature added after an install's roles were seeded: given once to the built-in roles that have them in
    /// <see cref="PermissionHelper.DefaultRolePermissions"/> (Admin, Manager), so the feature is usable after the update without a trip
    /// to the Users page. A marker per batch makes it a one-time grant: taking one away afterwards sticks.
    /// </summary>
    private static readonly (string Marker, string[] Names)[] AddedLater =
    [
        ("RoleDefaultsGranted.Expenses", [PermissionHelper.Permissions.Expenses_View, PermissionHelper.Permissions.Expenses_Manage]),
        ("RoleDefaultsGranted.Employees", [PermissionHelper.Permissions.Employees_View, PermissionHelper.Permissions.Employees_Manage]),
        // Admin lacked Settings.View that Manager has, and people can only hand out roles they hold all of (Users page).
        ("RoleDefaultsGranted.AdminSettingsView", [PermissionHelper.Permissions.Settings_View]),
        // Payments became numbered vouchers and hand corrections got their own permission (Dec 2026).
        ("RoleDefaultsGranted.Vouchers", [PermissionHelper.Permissions.Customers_CollectPayment, PermissionHelper.Permissions.Customers_AdjustDebt,
            PermissionHelper.Permissions.Suppliers_Pay, PermissionHelper.Permissions.Suppliers_AdjustDebt]),
    ];

    private async Task GrantAddedLaterAsync(Dictionary<string, Permission> permissions)
    {
        foreach (var (marker, names) in AddedLater)
        {
            if (await _db.AppSettings.AnyAsync(s => s.Name == marker)) continue;

            var roleNames = PermissionHelper.DefaultRolePermissions.Keys.ToArray();
            var roles = await _db.Roles.Where(r => roleNames.Contains(r.Name)).ToListAsync();
            foreach (var role in roles)
            {
                foreach (var name in names.Where(n => PermissionHelper.DefaultRolePermissions[role.Name].Contains(n)))
                {
                    var permissionId = permissions[name].Id;
                    if (!await _db.RolePermissions.AnyAsync(rp => rp.RoleId == role.Id && rp.PermissionId == permissionId))
                        _db.RolePermissions.Add(new RolePermission(role.Id, permissionId));
                }
            }

            _db.AppSettings.Add(new AppSetting(marker, "true", "Added-later permissions given to the built-in roles.", "bool"));
            await _db.SaveChangesAsync();
            _cache.Clear();
        }
    }

    /// <summary>
    /// SuperAdmin always holds every permission. Access is decided in code (<see cref="GetUserAccessAsync"/>), but the grants are also
    /// kept in the database - on every start, so a permission added by a new version is ticked for it from the first launch and
    /// anything reading the stored grants agrees with what the role editor shows.
    /// </summary>
    private async Task GrantEverythingToSuperAdminAsync(Dictionary<string, Permission> permissions)
    {
        var superAdmin = await _db.Roles
            .Include(r => r.RolePermissions)
            .FirstOrDefaultAsync(r => r.IsSystemRole && r.Name == PermissionHelper.Roles.SuperAdmin);
        if (superAdmin is null) return;

        var changed = false;
        foreach (var permission in permissions.Values)
        {
            var existing = superAdmin.RolePermissions.FirstOrDefault(rp => rp.PermissionId == permission.Id);
            if (existing is null)
            {
                _db.RolePermissions.Add(new RolePermission(superAdmin.Id, permission.Id));
                changed = true;
            }
            else if (!existing.IsGranted)
            {
                existing.IsGranted = true;
                changed = true;
            }
        }

        if (changed)
        {
            await _db.SaveChangesAsync();
            _cache.Clear();
        }
    }

    public async Task<UserAccess?> GetUserAccessAsync(int userId)
    {
        if (_cache.TryGet(userId, out var cached))
            return cached;

        var user = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive && !u.IsDeleted)
            .Select(u => new { u.RoleId, RoleName = u.Role.Name, u.Role.IsSystemRole })
            .FirstOrDefaultAsync();

        UserAccess? access = null;
        if (user is not null)
        {
            string[] permissions;
            if (IsSuperAdmin(user.RoleName, user.IsSystemRole))
            {
                permissions = PermissionHelper.Permissions.All;
            }
            else
            {
                var granted = await _db.RolePermissions.AsNoTracking()
                    .Where(rp => rp.RoleId == user.RoleId && rp.IsGranted)
                    .Select(rp => rp.Permission.Name)
                    .ToListAsync();
                permissions = PermissionHelper.Permissions.Normalize(granted).ToArray();
            }

            access = new UserAccess(user.RoleId, user.RoleName, permissions);
        }

        _cache.Set(userId, access);
        return access;
    }

    public async Task<IReadOnlySet<string>> HeldByAsync(int userId)
        => (await GetUserAccessAsync(userId))?.Permissions.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>();

    public async Task<bool> CanHandOutRoleAsync(int actorId, int roleId)
        => await GetAsync(roleId) is { } role && Covers(await HeldByAsync(actorId), role.Permissions);

    public async Task<bool> CanManageUserAsync(int actorId, int userId)
    {
        var roleId = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (int?)u.RoleId).FirstOrDefaultAsync();
        return roleId is null || await CanHandOutRoleAsync(actorId, roleId.Value);
    }

    private static bool Covers(IReadOnlySet<string> held, IEnumerable<string> permissions) => permissions.All(held.Contains);

    public async Task<List<RoleSummary>> ListAsync()
    {
        var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync();

        var counts = await _db.Users.AsNoTracking()
            .GroupBy(u => u.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoleId, x => x.Count);

        var grants = (await _db.RolePermissions.AsNoTracking()
                .Where(rp => rp.IsGranted)
                .Select(rp => new { rp.RoleId, rp.Permission.Name })
                .ToListAsync())
            .GroupBy(x => x.RoleId)
            .ToDictionary(g => g.Key, g => PermissionHelper.Permissions.Normalize(g.Select(x => x.Name)).ToArray());

        return roles.Select(r =>
        {
            var superAdmin = IsSuperAdmin(r.Name, r.IsSystemRole);
            return new RoleSummary(
                r.Id, r.Name, r.Description, r.IsSystemRole, superAdmin,
                counts.GetValueOrDefault(r.Id),
                // Reported as the whole catalog so the editor shows SuperAdmin ticked through.
                superAdmin ? PermissionHelper.Permissions.All : grants.GetValueOrDefault(r.Id) ?? Array.Empty<string>(),
                r.CreatedAt);
        }).ToList();
    }

    public async Task<RoleSummary?> GetAsync(int roleId)
        => (await ListAsync()).FirstOrDefault(r => r.Id == roleId);

    public async Task<RoleResult> CreateAsync(string? name, string? description, IEnumerable<string>? permissions, int? actorId = null)
    {
        name = name?.Trim() ?? string.Empty;
        var refused = await ValidateNameAsync(name, exceptRoleId: null);
        if (refused is not null) return refused;

        var wanted = PermissionHelper.Permissions.Normalize(permissions);
        if (actorId is { } creator && !Covers(await HeldByAsync(creator), wanted))
            return BeyondOwnAccess();

        var role = new Role(name, string.IsNullOrWhiteSpace(description) ? null : description.Trim());
        var permissionIds = await PermissionIdsAsync(wanted);
        foreach (var permissionName in wanted)
            role.RolePermissions.Add(new RolePermission(0, permissionIds[permissionName]));

        _db.Roles.Add(role);
        await _db.SaveChangesAsync();
        _cache.Clear();
        return RoleResult.Ok(role.Id);
    }

    public async Task<RoleResult> UpdateAsync(int roleId, string? name, string? description, IEnumerable<string>? permissions, int? actorId = null)
    {
        var role = await _db.Roles
            .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(r => r.Id == roleId);
        if (role is null) return RoleResult.Fail("Role not found.", RoleErrors.NotFound);
        if (IsSuperAdmin(role.Name, role.IsSystemRole))
            return RoleResult.Fail("The SuperAdmin role always holds every permission and cannot be edited.", RoleErrors.SuperAdminLocked);

        // Nobody can reshape a role that grants more than they hold, nor make one grant more than they hold.
        if (actorId is { } editor)
        {
            var held = await HeldByAsync(editor);
            var current = role.RolePermissions.Where(rp => rp.IsGranted).Select(rp => rp.Permission.Name).Where(PermissionHelper.Permissions.IsValid);
            if (!Covers(held, current) || !Covers(held, PermissionHelper.Permissions.Normalize(permissions)))
                return BeyondOwnAccess();
        }

        name = name?.Trim() ?? string.Empty;
        var refused = await ValidateNameAsync(name, exceptRoleId: roleId);
        if (refused is not null) return refused;

        role.Name = name;
        role.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        // The editor always submits the full tick state, so the stored grants are made to match it exactly.
        // Rows for permissions that are no longer in the catalog are not the editor's to touch.
        var wanted = PermissionHelper.Permissions.Normalize(permissions).ToHashSet();
        var have = new HashSet<string>();
        foreach (var grant in role.RolePermissions.ToList())
        {
            var permissionName = grant.Permission.Name;
            if (!PermissionHelper.Permissions.IsValid(permissionName)) continue;

            if (wanted.Contains(permissionName))
            {
                grant.IsGranted = true;
                have.Add(permissionName);
            }
            else
            {
                _db.RolePermissions.Remove(grant);
            }
        }

        var missing = wanted.Where(w => !have.Contains(w)).ToList();
        var permissionIds = await PermissionIdsAsync(missing);
        foreach (var permissionName in missing)
            role.RolePermissions.Add(new RolePermission(role.Id, permissionIds[permissionName]));

        await _db.SaveChangesAsync();
        _cache.Clear();
        return RoleResult.Ok(role.Id);
    }

    public async Task<RoleResult> DeleteAsync(int roleId, int? actorId = null)
    {
        var role = await _db.Roles.Include(r => r.RolePermissions).FirstOrDefaultAsync(r => r.Id == roleId);
        if (role is null) return RoleResult.Fail("Role not found.", RoleErrors.NotFound);
        if (role.IsSystemRole) return RoleResult.Fail("Built-in roles cannot be deleted.", RoleErrors.SystemRole);
        if (actorId is { } remover && !await CanHandOutRoleAsync(remover, roleId)) return BeyondOwnAccess();

        // The foreign key is restrictive, so this would fail at the database anyway - answer with something
        // the page can show instead of a constraint violation.
        if (await _db.Users.AnyAsync(u => u.RoleId == roleId))
            return RoleResult.Fail("Users still hold this role - move them to another role first.", RoleErrors.InUse);

        _db.RolePermissions.RemoveRange(role.RolePermissions);
        _db.Roles.Remove(role);
        await _db.SaveChangesAsync();
        _cache.Clear();
        return RoleResult.Ok(roleId);
    }

    private static RoleResult BeyondOwnAccess()
        => RoleResult.Fail("You can only give out permissions you hold yourself.", RoleErrors.BeyondOwnAccess);

    private async Task<RoleResult?> ValidateNameAsync(string name, int? exceptRoleId)
    {
        if (name.Length == 0) return RoleResult.Fail("Name is required.", RoleErrors.NameRequired);
        if (name.Length > MaxNameLength) return RoleResult.Fail($"Name can be at most {MaxNameLength} characters.", RoleErrors.NameTooLong);

        var lowered = name.ToLower();
        if (await _db.Roles.AnyAsync(r => r.Id != exceptRoleId && r.Name.ToLower() == lowered))
            return RoleResult.Fail("A role with that name already exists.", RoleErrors.NameTaken);

        return null;
    }

    private async Task<Dictionary<string, int>> PermissionIdsAsync(IReadOnlyCollection<string> names)
    {
        if (names.Count == 0) return new Dictionary<string, int>();
        return await _db.Permissions.Where(p => names.Contains(p.Name)).ToDictionaryAsync(p => p.Name, p => p.Id);
    }
}
