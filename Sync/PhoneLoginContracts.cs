namespace Sync;

// What the shop PC and the cloud say to each other about phone logins (/api/sync/phone-logins, device token).
// The password is never in any of them: the shop PC sends what LoginKey.Lock made from it.

/// <param name="Role"><c>owner</c>, <c>manager</c>, <c>staff</c>, or <c>custom</c> for permissions set another way.</param>
/// <param name="UnlocksWithPassword">True when the password also opens the shop's data; false when the phone needs the recovery code.</param>
public sealed record PhoneLoginView(
    int Id, string SignIn, string DisplayName, string Role, bool IsActive, bool UnlocksWithPassword,
    DateTime CreatedAtUtc, DateTime? LastSignInAtUtc);

public sealed record PhoneLoginCreateRequest(
    string SignIn, string? DisplayName, string Role, string Salt, int Iterations, string Proof, string WrappedKey);

public sealed record PhoneLoginPasswordRequest(string Salt, int Iterations, string Proof, string WrappedKey);

public sealed record PhoneLoginRoleRequest(string Role);
