using System.IO;
using System.Text.Json;
using Imaging.BackgroundRemoval;

namespace BackgroundRemover;

/// <summary>The choices in the window, remembered between runs (in %LocalAppData%\NexPOS, beside the POS's own files).</summary>
internal sealed class Settings
{
    /// <summary>The results' folder, next to each photo, when no single folder is chosen.</summary>
    public const string NextToPhotoFolder = "no-background";

    public CutoutBackground Background { get; set; } = CutoutBackground.White;
    public CutoutShape Shape { get; set; } = CutoutShape.Keep;
    public int MaxSide { get; set; } = 1000;

    /// <summary>One folder for every result; null = a <see cref="NextToPhotoFolder"/> folder next to each photo.</summary>
    public string? OutFolder { get; set; }

    public static string AppFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPOS");

    /// <summary>The POS keeps its model here too, so a PC that removed a background in the POS has it already.</summary>
    public static string ModelFolder => Path.Combine(AppFolder, "models");

    private static string FilePath => Path.Combine(AppFolder, "background-remover.json");

    public CutoutFrameOptions Frame => new(Background, Shape, MaxSide);

    public static Settings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings() : new Settings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Settings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only a convenience: the next run starts from the defaults.
        }
    }
}
