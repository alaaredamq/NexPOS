using System.Security.Cryptography;
using System.Text;

namespace Common.Licensing;

/// <summary>
/// How an extra PC and the main PC prove to each other that they hold the same pairing code, without ever sending it.
/// <para>
/// The main PC's certificate is self-signed, so on the first contact nothing vouches for it. The code does: both sides mix the
/// certificate each of them sees into what they prove. A PC standing in between would have to show a certificate of its own, and
/// then neither proof matches. It also cannot work the code out from a proof it captured in the 15 minutes the code lives,
/// because every guess costs <see cref="Iterations"/> rounds.
/// </para>
/// </summary>
public static class PairingProof
{
    public const int CodeLength = 8;
    public const int Iterations = 200_000;

    private static readonly byte[] Salt = "Coduo POS pairing v1"u8.ToArray();

    /// <summary>Upper-cases and drops everything but letters and digits, so "abcd 2345" works. Null if it cannot be a code.</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw) if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));
        return sb.Length == CodeLength ? sb.ToString() : null;
    }

    /// <summary>The slow hash of a (normalized) code, as 64 hex characters: what the main PC stores while the code is open.</summary>
    public static string KeyOf(string normalizedCode) =>
        Convert.ToHexStringLower(Rfc2898DeriveBytes.Pbkdf2(normalizedCode, Salt, Iterations, HashAlgorithmName.SHA256, 32));

    public static string NewNonce() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>What the extra PC sends.</summary>
    public static string OfExtraPc(string key, string certificateSha256, string nonce) => Mac(key, "extra", certificateSha256, nonce);

    /// <summary>What the main PC answers with, so the extra PC knows it reached the PC the code came from.</summary>
    public static string OfMainPc(string key, string certificateSha256, string nonce, string token) => Mac(key, "main", certificateSha256, nonce, token);

    public static bool Matches(string expected, string? given) =>
        given is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.UTF8.GetBytes(given));

    private static string Mac(string key, params string[] parts) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Convert.FromHexString(key), Encoding.UTF8.GetBytes(string.Join('|', parts))));
}
