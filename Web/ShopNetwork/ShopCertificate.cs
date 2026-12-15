using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Web.ShopNetwork;

/// <summary>
/// The main PC's own certificate for the shop network. Self-signed on purpose: an extra PC does not trust a name or an authority, it
/// remembers this exact certificate when it pairs and accepts nothing else afterwards. Made on first use.
/// </summary>
public sealed class ShopCertificate(string path)
{
    private readonly Lazy<X509Certificate2> _certificate = new(() => GetOrCreate(path));

    public X509Certificate2 Value => _certificate.Value;

    /// <summary>SHA-256 of the certificate, lower-case hex: what the extra PCs remember.</summary>
    public string Sha256 => Fingerprint(Value);

    public static string Fingerprint(X509Certificate certificate) => Convert.ToHexStringLower(SHA256.HashData(certificate.GetRawCertData()));

    private static X509Certificate2 GetOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=Coduo POS shop network", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false)); // server
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(30));
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, made.Export(X509ContentType.Pkcs12));
            File.Move(temp, path, overwrite: true);
        }

        // From the file even when it was just made: Windows' TLS cannot use a key that only lives in memory.
        return X509CertificateLoader.LoadPkcs12FromFile(path, null);
    }
}
