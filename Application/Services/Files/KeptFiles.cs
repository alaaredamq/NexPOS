namespace Application.Services.Files;

/// <summary>
/// Rules shared by every place that keeps a file in the shop's database (receipt papers, attendance documents): only pictures (JPEG, PNG,
/// WebP) and PDFs, recognised by their first bytes rather than by what the browser says, and a stored name with no folder and the extension
/// that matches what the file really is.
/// </summary>
public static class KeptFiles
{
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>The real type of the bytes, or null when it is not one that may be kept.</summary>
    public static string? Sniff(byte[] b)
    {
        bool Starts(params byte[] sig) => b.Length >= sig.Length && sig.Select((x, i) => b[i] == x).All(x => x);
        if (Starts(0xFF, 0xD8, 0xFF)) return "image/jpeg";
        if (Starts(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return "image/png";
        if (Starts(0x25, 0x50, 0x44, 0x46, 0x2D)) return "application/pdf"; // %PDF-
        if (b.Length >= 12 && Starts(0x52, 0x49, 0x46, 0x46) && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "image/webp";
        return null;
    }

    /// <summary>The file's own name without any folder, and with the extension that matches <paramref name="type"/>.</summary>
    public static string CleanName(string? fileName, string type, string fallbackStem)
    {
        var name = Path.GetFileName((fileName ?? "").Replace('\\', '/').Split('/').Last()).Trim();
        var extension = type switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".pdf",
        };
        var stem = Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(stem)) stem = fallbackStem;
        if (stem.Length > 200) stem = stem[..200];
        var current = Path.GetExtension(name).ToLowerInvariant();
        var keep = current == extension || (extension == ".jpg" && current == ".jpeg");
        return keep ? stem + current : stem + extension;
    }
}
