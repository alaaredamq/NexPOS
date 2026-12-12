namespace Imaging.BackgroundRemoval;

/// <summary>
/// How a host runs background removal. Bound from the <c>BackgroundRemoval</c> configuration section by
/// <see cref="BackgroundRemovalServiceCollectionExtensions.AddBackgroundRemoval"/>; the host sets <see cref="ModelFolder"/> in code.
/// </summary>
public sealed class BackgroundRemovalOptions
{
    public const string Section = "BackgroundRemoval";

    /// <summary>False turns the feature off on this machine (a small server without the memory for the model): status says <c>off</c>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Where the model file is kept (downloaded once, or copied in by hand). Required.</summary>
    public string ModelFolder { get; set; } = "";

    /// <summary>Where to download the model from. Empty = the pinned public file; a mirror of another file needs its own <see cref="ModelSha256"/>.</summary>
    public string? ModelUrl { get; set; }

    /// <summary>The model file's SHA-256 (hex). Empty = the pinned public file's.</summary>
    public string? ModelSha256 { get; set; }

    /// <summary>
    /// Frees the model's memory (several hundred MB) once nobody has used it for this long; the next picture loads it again (a second or two).
    /// Null keeps it loaded for the life of the app, which suits a shop PC.
    /// </summary>
    public TimeSpan? UnloadWhenIdleFor { get; set; }
}
