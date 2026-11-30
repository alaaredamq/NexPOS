using Application.IServices.Licensing;
using Application.IServices.Users;
using Core.Entities.Users;
using Microsoft.Extensions.Localization;
using Web.Api.Infrastructure;
using Web.Api.Users.Contracts;
using Web.Helpers;
using Web.Services;

namespace Web.Api.Users;

public interface IUserApiService
{
    /// <param name="actorId">The signed-in user. Every method judges <see cref="UserDto.WithinYourAccess"/> and the changes against their permissions.</param>
    Task<PagedResult<UserDto>> ListAsync(PagedQuery query, int actorId);

    Task<UserSummaryDto> SummaryAsync();

    /// <summary>Null when the user does not exist.</summary>
    Task<UserDto?> GetAsync(int id, int actorId);

    /// <summary>
    /// Throws <see cref="UserRuleException"/> for a taken username / email, an unknown role, a role that grants more than the actor holds,
    /// or a username that is empty once trimmed.
    /// </summary>
    Task<UserDto> CreateAsync(UserCreateRequest request, int actorId);

    /// <summary>
    /// Null when the user does not exist. Throws <see cref="UserRuleException"/> for a taken email, an unknown role or one beyond the actor's
    /// access, and <see cref="UserBeyondAccessException"/> when the user's current role is beyond it.
    /// </summary>
    Task<UserDto?> UpdateAsync(int id, UserUpdateRequest request, int actorId);

    /// <summary>
    /// Throws <see cref="UserInUseException"/> for a user with sales, receipts or sessions on record and <see cref="UserBeyondAccessException"/>
    /// for one whose role is beyond the actor's access; false when the user does not exist.
    /// </summary>
    Task<bool> DeleteAsync(int id, int actorId);

    /// <summary>The user must choose their own PIN at the next sign-in. False when the user does not exist. Throws <see cref="UserBeyondAccessException"/>.</summary>
    Task<bool> ResetPinAsync(int id, string newPin, int actorId);

    /// <summary>Null when the user does not exist. Throws <see cref="UserBeyondAccessException"/>.</summary>
    Task<UserDto?> SetActiveAsync(int id, bool isActive, int actorId);
}

/// <summary>A field of the request breaks a rule the DTO attributes cannot judge; <see cref="Field"/> is the request property.</summary>
public sealed class UserRuleException : Exception
{
    public string Field { get; }

    public UserRuleException(string field, string message) : base(message) => Field = field;
}

/// <summary>The user's role grants a permission the signed-in user does not hold, so the signed-in user cannot change or remove them.</summary>
public sealed class UserBeyondAccessException : Exception
{
    public UserBeyondAccessException(string message) : base(message)
    {
    }
}

/// <summary>The user cannot be removed because sales, receipts or sessions point at them: deactivate instead.</summary>
public sealed class UserInUseException : Exception
{
    public UserInUseException(string message) : base(message)
    {
    }
}

/// <summary>Maps the shared user and role services to the API's DTOs. The rules (PIN hashing, access cache) stay in those services.</summary>
public sealed class UserApiService : IUserApiService
{
    private static readonly string[] SortColumns = { "name", "username", "email", "role", "isActive", "lastLoginAt", "createdAt" };

    private readonly IUserService _users;
    private readonly IRoleAccessService _roles;
    private readonly IStringLocalizer<SharedResource> _text;
    private readonly IUserLimitGuard _limit;

    public UserApiService(IUserService users, IRoleAccessService roles, IStringLocalizer<SharedResource> text, IUserLimitGuard limit)
    {
        _users = users;
        _roles = roles;
        _text = text;
        _limit = limit;
    }

    public async Task<PagedResult<UserDto>> ListAsync(PagedQuery query, int actorId)
    {
        var roles = await RolesForAsync(actorId);
        IEnumerable<UserDto> rows = (await _users.GetAllAsync()).Select(u => ToDto(u, roles));

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            rows = rows.Where(u =>
                u.Username.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.Email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                $"{u.FirstName} {u.LastName}".Contains(term, StringComparison.OrdinalIgnoreCase) ||
                u.RoleName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return PagedResult<UserDto>.From(Sort(rows, query), query);
    }

    public async Task<UserSummaryDto> SummaryAsync()
    {
        var users = await _users.GetAllAsync();
        var roles = await _roles.ListAsync();
        // "Admin" is whoever can manage users and roles - role names are the store's to choose.
        var adminRoleIds = roles.Where(r => r.Permissions.Contains(PermissionHelper.Permissions.Users_Manage)).Select(r => r.Id).ToHashSet();

        return new UserSummaryDto
        {
            TotalUsers = users.Count,
            TotalRoles = roles.Count,
            ActiveUsers = users.Count(u => u.IsActive),
            AdminUsers = users.Count(u => adminRoleIds.Contains(u.RoleId)),
        };
    }

    public async Task<UserDto?> GetAsync(int id, int actorId)
    {
        var user = await FindAsync(id);
        return user is null ? null : ToDto(user, await RolesForAsync(actorId));
    }

    public async Task<UserDto> CreateAsync(UserCreateRequest request, int actorId)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim();
        if (username.Length == 0) throw new UserRuleException("username", _text["Usr_UsernameInvalid"]);

        var roles = await RolesForAsync(actorId);
        EnsureAssignable(roles, request.RoleId);
        if (!await _users.IsUsernameUniqueAsync(username)) throw new UserRuleException("username", _text["Usr_UsernameTaken"]);
        if (!await _users.IsEmailUniqueAsync(email)) throw new UserRuleException("email", _text["Usr_EmailTaken"]);
        if (request.IsActive) await _limit.EnsureRoomForActiveUserAsync();

        var user = new User(username, email, "temp_hash", request.RoleId, Clean(request.FirstName), Clean(request.LastName))
        {
            IsActive = request.IsActive,
        };

        // The admin-chosen PIN is the account's only credential; the user must change it at first sign-in.
        var created = await _users.CreateWithPinAsync(user, request.Pin);
        _roles.InvalidateAccess();
        return ToDto(created, roles);
    }

    public async Task<UserDto?> UpdateAsync(int id, UserUpdateRequest request, int actorId)
    {
        var user = await FindAsync(id);
        if (user is null) return null;

        var roles = await RolesForAsync(actorId);
        EnsureManageable(roles, user);
        var email = request.Email.Trim();
        if (!await _users.IsEmailUniqueAsync(email, id)) throw new UserRuleException("email", _text["Usr_EmailTaken"]);
        EnsureAssignable(roles, request.RoleId);
        if (request.IsActive && !user.IsActive) await _limit.EnsureRoomForActiveUserAsync(id);

        user.FirstName = Clean(request.FirstName);
        user.LastName = Clean(request.LastName);
        user.Email = email;
        user.IsActive = request.IsActive;
        user.RoleId = request.RoleId;

        await _users.UpdateAsync(id, user);
        _roles.InvalidateAccess(); // role and active flag feed the signed-in user's permissions
        return ToDto(user, roles);
    }

    public async Task<bool> DeleteAsync(int id, int actorId)
    {
        if (await FindAsync(id) is not { } user) return false;
        EnsureManageable(await RolesForAsync(actorId), user);

        try
        {
            await _users.DeleteAsync(id);
        }
        catch (InvalidOperationException)
        {
            // Sales, receipts, sessions or backups made by this user still reference them.
            throw new UserInUseException(_text["Usr_InUse"]);
        }

        _roles.InvalidateAccess();
        return true;
    }

    public async Task<bool> ResetPinAsync(int id, string newPin, int actorId)
    {
        if (await FindAsync(id) is not { } user) return false;
        EnsureManageable(await RolesForAsync(actorId), user);

        // An admin-set PIN must be changed by the user on their next sign-in.
        await _users.SetPinAsync(id, newPin, requireChangeOnNextLogin: true);
        return true;
    }

    public async Task<UserDto?> SetActiveAsync(int id, bool isActive, int actorId)
    {
        var user = await FindAsync(id);
        if (user is null) return null;
        var roles = await RolesForAsync(actorId);
        EnsureManageable(roles, user);
        if (isActive && !user.IsActive) await _limit.EnsureRoomForActiveUserAsync(id);

        user.IsActive = isActive;
        await _users.UpdateAsync(id, user);
        _roles.InvalidateAccess();
        return ToDto(user, roles);
    }

    // The repository throws ArgumentNullException (not null) for an unknown id.
    private async Task<User?> FindAsync(int id)
    {
        try
        {
            return await _users.GetByIdAsync(id);
        }
        catch (ArgumentNullException)
        {
            return null;
        }
    }

    /// <summary>Each role's name and whether it is within the actor's access (grants nothing they do not hold).</summary>
    private async Task<Dictionary<int, (string Name, bool Within)>> RolesForAsync(int actorId)
    {
        var held = await _roles.HeldByAsync(actorId);
        return (await _roles.ListAsync()).ToDictionary(r => r.Id, r => (r.Name, r.Permissions.All(held.Contains)));
    }

    // People hand out only what they hold: a role that grants more than the actor has cannot be given by them.
    private void EnsureAssignable(IReadOnlyDictionary<int, (string Name, bool Within)> roles, int roleId)
    {
        if (!roles.TryGetValue(roleId, out var role)) throw new UserRuleException("roleId", _text["Usr_UnknownRole"]);
        if (!role.Within) throw new UserRuleException("roleId", _text["Usr_RoleBeyondOwnAccess"]);
    }

    // ...and someone whose role grants more than the actor has is out of their reach (no demoting, disabling or taking over their PIN).
    private void EnsureManageable(IReadOnlyDictionary<int, (string Name, bool Within)> roles, User user)
    {
        if (!roles.GetValueOrDefault(user.RoleId).Within) throw new UserBeyondAccessException(_text["Usr_BeyondOwnAccess"]);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static UserDto ToDto(User u, IReadOnlyDictionary<int, (string Name, bool Within)> roles) => new()
    {
        Id = u.Id,
        Username = u.Username,
        Email = u.Email,
        FirstName = u.FirstName,
        LastName = u.LastName,
        FullName = u.GetFullName(),
        RoleId = u.RoleId,
        RoleName = roles.GetValueOrDefault(u.RoleId).Name ?? string.Empty,
        WithinYourAccess = roles.GetValueOrDefault(u.RoleId).Within,
        IsActive = u.IsActive,
        MustChangePin = u.MustChangePin,
        LastLoginAt = u.LastLoginAt,
        CreatedAt = u.CreatedAt,
    };

    private static IEnumerable<UserDto> Sort(IEnumerable<UserDto> rows, PagedQuery query)
    {
        var column = SortColumns.FirstOrDefault(c => string.Equals(c, query.Sort, StringComparison.OrdinalIgnoreCase)) ?? "name";
        var desc = query.Descending;

        return column switch
        {
            "username" => Order(rows, u => u.Username, desc),
            "email" => Order(rows, u => u.Email, desc),
            "role" => Order(rows, u => u.RoleName, desc),
            "isActive" => Order(rows, u => u.IsActive, desc),
            "lastLoginAt" => Order(rows, u => u.LastLoginAt ?? DateTime.MinValue, desc),
            "createdAt" => Order(rows, u => u.CreatedAt, desc),
            _ => Order(rows, u => u.FullName, desc),
        };

        static IEnumerable<UserDto> Order<TKey>(IEnumerable<UserDto> source, Func<UserDto, TKey> key, bool descending)
        {
            // Name, then id, is the tie-breaker, so equal rows never swap between pages.
            var ordered = descending
                ? source.OrderByDescending(key, Comparer<TKey>.Default)
                : source.OrderBy(key, Comparer<TKey>.Default);
            return ordered.ThenBy(u => u.FullName, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.Id);
        }
    }
}
