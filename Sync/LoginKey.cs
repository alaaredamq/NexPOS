using System.Security.Cryptography;
using System.Text;

namespace Sync;

/// <summary>
/// Lets a phone login open the shop's data with its password instead of the recovery code, without the cloud ever being able to.
/// <para>
/// The shop PC (the only place that holds the <see cref="DataKey"/>) stretches the password with PBKDF2-SHA256 and a random salt, then
/// splits the result in two with HMAC: a <b>proof</b> that the cloud stores (hashed again) and checks at sign-in, and a <b>wrapping key</b>
/// that locks a copy of the shop key. The cloud keeps the salt, the iteration count, the hashed proof and the locked copy. The phone
/// (or the owner website) does the same stretching, sends only the proof, gets the locked copy back and opens it on the device.
/// The password itself never leaves the device it is typed on, and the proof cannot be turned back into the wrapping key.
/// </para>
/// <para>
/// The same steps live in <c>mobile/lib/crypto/login_key.dart</c> and <c>Cloud/wwwroot/owner/owner.js</c>; the tests share a vector.
/// The locked copy is a <see cref="RowCipher.Seal"/> blob (purpose <c>login-key</c>, context <c>shop</c>) of the 32 key bytes.
/// </para>
/// </summary>
public static class LoginKey
{
    public const string Kdf = "pbkdf2-sha256";
    public const int DefaultIterations = 600_000;
    public const int MinIterations = 100_000;
    public const int MaxIterations = 5_000_000;
    public const int SaltBytes = 16;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 100;

    private const string Purpose = "login-key";
    private const string Context = "shop";
    private static readonly byte[] ProofLabel = Encoding.UTF8.GetBytes("coduo-login-proof");
    private static readonly byte[] WrapLabel = Encoding.UTF8.GetBytes("coduo-login-wrap");

    /// <summary>What the cloud stores for one login (all base64 but the count). The password is not in it.</summary>
    public sealed record Locked(string Salt, int Iterations, string Proof, string WrappedKey);

    /// <summary>Locks <paramref name="key"/> with <paramref name="password"/> under a fresh salt.</summary>
    public static Locked Lock(DataKey key, string password, int iterations = DefaultIterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var (proof, wrap) = Derive(password, salt, iterations);
        var wrapped = new RowCipher(wrap).Seal(Purpose, Context, Convert.FromBase64String(key.ToBase64()));
        return new Locked(Convert.ToBase64String(salt), iterations, Convert.ToBase64String(proof), wrapped);
    }

    /// <summary>
    /// Locks one more key under a password whose salt and count are already set: an admin adding a branch locks that branch's key with the
    /// salt it signs in with, so the same password opens every branch.
    /// </summary>
    public static string LockWith(DataKey key, string password, string saltBase64, int iterations)
    {
        var (_, wrap) = Derive(password, Convert.FromBase64String(saltBase64), iterations);
        return new RowCipher(wrap).Seal(Purpose, Context, Convert.FromBase64String(key.ToBase64()));
    }

    /// <summary>The proof a device sends at sign-in (base64).</summary>
    public static string Proof(string password, string saltBase64, int iterations)
        => Convert.ToBase64String(Derive(password, Convert.FromBase64String(saltBase64), iterations).Proof);

    /// <summary>Opens a locked copy. Throws <see cref="CryptographicException"/> for the wrong password or an altered copy.</summary>
    public static DataKey Unlock(string wrappedKey, string password, string saltBase64, int iterations)
    {
        var (_, wrap) = Derive(password, Convert.FromBase64String(saltBase64), iterations);
        return DataKey.FromBase64(Convert.ToBase64String(new RowCipher(wrap).Open(Purpose, Context, wrappedKey)));
    }

    /// <summary>Whether what a shop PC sent has the shape of <see cref="Locked"/> (the cloud cannot check more than that).</summary>
    public static bool IsWellFormed(string? saltBase64, int iterations, string? proofBase64, string? wrappedKey)
    {
        if (iterations is < MinIterations or > MaxIterations) return false;
        if (Bytes(saltBase64) != SaltBytes || Bytes(proofBase64) != 32) return false;
        if (wrappedKey is null || !wrappedKey.StartsWith(RowCipher.Prefix, StringComparison.Ordinal)) return false;
        return Bytes(wrappedKey[RowCipher.Prefix.Length..]) == 12 + DataKey.Size + 16;
    }

    private static int Bytes(string? base64)
    {
        if (string.IsNullOrEmpty(base64) || base64.Length > 200) return -1;
        try { return Convert.FromBase64String(base64).Length; }
        catch (FormatException) { return -1; }
    }

    private static (byte[] Proof, byte[] Wrap) Derive(string password, byte[] salt, int iterations)
    {
        var master = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            return (HMACSHA256.HashData(master, ProofLabel), HMACSHA256.HashData(master, WrapLabel));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
        }
    }
}
