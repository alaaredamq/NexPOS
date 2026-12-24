using Application.Models;
using Core.Entities.Users;

namespace Application.IServices.Auth;

public interface IAuthService
{
    // Sign-in is by PIN only. The old password sign-in (POST api/Auth/login) was removed on 2026-12-22.
    Task<LoginResult> LoginWithPinAsync(string username, string pin, string? ipAddress = null, string? userAgent = null);
    Task LogoutAsync(string sessionToken);
    Task<UserSession?> ValidateSessionAsync(string sessionToken);
    Task<User?> GetCurrentUserAsync(string sessionToken);
    Task<bool> HasPermissionAsync(int userId, string permission);
    Task<List<string>> GetUserPermissionsAsync(int userId);
    Task RefreshSessionAsync(string sessionToken, string? ipAddress = null);
}
