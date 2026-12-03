using System.Diagnostics;
using Imaging.BackgroundRemoval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace BackgroundRemover;

/// <summary>
/// Removes the background from a batch of photos on this PC, for filling a client's online menu (or anything else) with clean pictures.
/// Runs only on your own machine: the photos never leave it, and nothing runs on the Cloud. Uses the same shared service as the POS
/// (<see cref="IBackgroundRemovalService"/> in the Imaging project), and the same model folder, so a PC with the POS has the model already.
/// </summary>
internal static class Program
{
    private const string Usage = """
        Coduo background remover: takes the background out of photos, on this PC.

          BackgroundRemover <photo or folder> [more...] [options]

        Options
          --out <folder>          Where the results go (default: a "no-background" folder next to each photo).
          --background <kind>     white (default, saved as JPEG) or transparent (saved as PNG).
          --frame <shape>         none (default: keep the photo's own frame), square, or wide (3:2).
                                  square and wide centre the item with an even margin around it.
          --size <px>             Longest side of the result (default 1000, what the online menu keeps; 200..1600).
          --overwrite             Redo photos that already have a result (default: skip them).
          --models <folder>       Where the model file is (default: the POS's own, %LocalAppData%\NexPOS\models).

        The first run downloads the model once (about 190 MB). Photos: JPEG, PNG or WebP.
        A result the tool doubts (almost nothing kept, nothing removed, the middle removed) is listed at the end: look at those before using them.
        """;

    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp"];

    private static async Task<int> Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage);
            return 2;
        }
        if (options.Help || options.Inputs.Count == 0)
        {
            Console.WriteLine(Usage);
            return options.Help ? 0 : 2;
        }

        var photos = Collect(options.Inputs, out var missing);
        foreach (var m in missing) Console.Error.WriteLine($"Not found: {m}");
        if (photos.Count == 0)
        {
            Console.Error.WriteLine("No JPEG, PNG or WebP photos to work on.");
            return 1;
        }

        using var provider = Services(options.ModelFolder);
        var remover = provider.GetRequiredService<IBackgroundRemovalService>();
        if (!await EnsureModelAsync(remover)) return 1;

        Console.WriteLine($"{photos.Count} photo(s). Results: {options.Background}, {options.Frame} frame, {options.Size} px.");
        var doubtful = new List<(string File, string Warning)>();
        int done = 0, skipped = 0, failed = 0;
        var clock = Stopwatch.StartNew();

        for (var i = 0; i < photos.Count; i++)
        {
            var (photo, root) = photos[i];
            var target = TargetPath(photo, root, options);
            var label = $"[{i + 1}/{photos.Count}] {Path.GetFileName(photo)}";
            if (File.Exists(target) && !options.Overwrite)
            {
                Console.WriteLine($"{label}: already done, skipped");
                skipped++;
                continue;
            }

            try
            {
                var cut = await remover.RemoveAsync(await File.ReadAllBytesAsync(photo));
                var output = Finish(cut.Png, options) ?? throw new BackgroundRemovalException("empty", "Nothing was left after removing the background.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target, output);
                done++;
                if (cut.Warning is not null) doubtful.Add((target, cut.Warning));
                Console.WriteLine($"{label}: done{(cut.Warning is null ? "" : $" (check it: {Explain(cut.Warning)})")}");
            }
            catch (BackgroundRemovalException e)
            {
                failed++;
                Console.Error.WriteLine($"{label}: failed, {e.Message}");
                if (e.Code == "unavailable") break; // the same for every photo that follows
            }
            catch (IOException e)
            {
                failed++;
                Console.Error.WriteLine($"{label}: failed, {e.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Done: {done}, skipped: {skipped}, failed: {failed}, in {clock.Elapsed:m\\:ss}.");
        if (doubtful.Count > 0)
        {
            Console.WriteLine("Look at these before using them:");
            foreach (var (file, warning) in doubtful) Console.WriteLine($"  {file}  ({Explain(warning)})");
        }
        return failed > 0 ? 1 : 0;
    }

    private static ServiceProvider Services(string modelFolder)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddBackgroundRemoval(o => o.ModelFolder = modelFolder);
        return services.BuildServiceProvider();
    }

    /// <summary>Downloads the model the first time, with a progress line. False when it cannot be had.</summary>
    private static async Task<bool> EnsureModelAsync(IBackgroundRemovalService remover)
    {
        var status = remover.Status();
        if (status.State == "ready") return true;

        Console.WriteLine($"Downloading the background-removal model once (about {status.TotalBytes / 1_048_576} MB) into {status.ModelFolder}");
        remover.Prepare();
        while ((status = remover.Status()).State == "downloading")
        {
            var share = status.TotalBytes > 0 ? (double)status.DownloadedBytes / status.TotalBytes : 0;
            Console.Write($"\r  {status.DownloadedBytes / 1_048_576} of {status.TotalBytes / 1_048_576} MB ({share:P0})   ");
            await Task.Delay(500);
        }
        Console.WriteLine();
        if (status.State == "ready") return true;

        Console.Error.WriteLine($"The model could not be downloaded: {status.Error}");
        Console.Error.WriteLine($"Without internet, copy {BackgroundRemovalService.ModelFileName} into {status.ModelFolder} and run again.");
        return false;
    }

    /// <summary>The photos to work on, each with the folder it was found under (so results keep the same sub-folders).</summary>
    private static List<(string Photo, string Root)> Collect(IEnumerable<string> inputs, out List<string> missing)
    {
        missing = [];
        var photos = new List<(string, string)>();
        foreach (var input in inputs)
        {
            var path = Path.GetFullPath(input);
            if (Directory.Exists(path))
            {
                photos.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(IsPhoto)
                    // Never take earlier results as new photos.
                    .Where(f => !Path.GetRelativePath(path, f).Split(Path.DirectorySeparatorChar).Contains(Options.DefaultOutFolder))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(f => (f, path)));
            }
            else if (File.Exists(path) && IsPhoto(path))
            {
                photos.Add((path, Path.GetDirectoryName(path)!));
            }
            else
            {
                missing.Add(input);
            }
        }
        return photos.DistinctBy(p => p.Item1, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsPhoto(string file) => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    private static string TargetPath(string photo, string root, Options options)
    {
        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(photo)!);
        var folder = options.OutFolder is null
            ? Path.Combine(Path.GetDirectoryName(photo)!, Options.DefaultOutFolder)
            : Path.GetFullPath(Path.Combine(options.OutFolder, relative));
        var ext = options.Background == "transparent" ? ".png" : ".jpg";
        return Path.Combine(folder, Path.GetFileNameWithoutExtension(photo) + ext);
    }

    private static string Explain(string warning) => warning switch
    {
        CutoutWarnings.LittleKept => "almost everything was removed",
        CutoutWarnings.NothingRemoved => "hardly anything was removed",
        CutoutWarnings.MiddleRemoved => "the middle was removed",
        _ => warning,
    };

    // ---- the result: framed, sized and saved ------------------------------------------------------------

    /// <summary>The cutout framed and sized as asked, encoded; null when nothing visible is left.</summary>
    private static byte[]? Finish(byte[] png, Options options)
    {
        using var cutout = SKBitmap.Decode(png);
        if (cutout is null) return null;

        SKRectI source;
        int width, height;
        if (options.Frame == "none")
        {
            source = new SKRectI(0, 0, cutout.Width, cutout.Height);
            var scale = Math.Min(1.0, (double)options.Size / Math.Max(cutout.Width, cutout.Height));
            width = Math.Max(1, (int)Math.Round(cutout.Width * scale));
            height = Math.Max(1, (int)Math.Round(cutout.Height * scale));
        }
        else
        {
            if (OpaqueBox(cutout) is not { } box) return null;
            source = box;
            // The item fills at most 84% of the width and 80% of the height, centred; never enlarged past its own pixels.
            var aspect = options.Frame == "wide" ? 1.5 : 1.0;
            var needW = Math.Max(box.Width / 0.84, box.Height / 0.80 * aspect);
            width = (int)Math.Round(Math.Clamp(needW, 200, options.Size));
            height = (int)Math.Round(width / aspect);
        }

        using var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(result))
        {
            canvas.Clear(options.Background == "white" ? SKColors.White : SKColors.Transparent);
            SKRect dest;
            if (options.Frame == "none")
            {
                dest = new SKRect(0, 0, width, height);
            }
            else
            {
                var scale = Math.Min(Math.Min(width * 0.84f / source.Width, height * 0.80f / source.Height), 1f);
                float w = source.Width * scale, h = source.Height * scale;
                dest = SKRect.Create((width - w) / 2, (height - h) / 2, w, h);
            }
            using var image = SKImage.FromBitmap(cutout);
            canvas.DrawImage(image, source, dest, new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        using var final = SKImage.FromBitmap(result);
        using var data = options.Background == "white"
            ? final.Encode(SKEncodedImageFormat.Jpeg, 90)
            : final.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>The smallest box holding every pixel that is more than faintly visible; null when the cutout is empty.</summary>
    private static SKRectI? OpaqueBox(SKBitmap bitmap)
    {
        int minX = bitmap.Width, minY = bitmap.Height, maxX = -1, maxY = -1;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            if (bitmap.GetPixel(x, y).Alpha <= 10) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        return maxX < 0 ? null : new SKRectI(minX, minY, maxX + 1, maxY + 1);
    }
}

internal sealed class Options
{
    public const string DefaultOutFolder = "no-background";

    public List<string> Inputs { get; } = [];
    public string? OutFolder { get; private set; }
    public string Background { get; private set; } = "white";
    public string Frame { get; private set; } = "none";
    public int Size { get; private set; } = 1000;
    public bool Overwrite { get; private set; }
    public bool Help { get; private set; }

    public string ModelFolder { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPOS", "models");

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{arg} needs a value.");
            switch (arg.ToLowerInvariant())
            {
                case "-h" or "--help" or "/?":
                    o.Help = true;
                    break;
                case "--out":
                    o.OutFolder = Value();
                    break;
                case "--background":
                    o.Background = OneOf(arg, Value(), "white", "transparent");
                    break;
                case "--frame":
                    o.Frame = OneOf(arg, Value(), "none", "square", "wide");
                    break;
                case "--size":
                    o.Size = int.TryParse(Value(), out var size) && size is >= 200 and <= BackgroundRemovalService.MaxSide
                        ? size
                        : throw new ArgumentException($"--size must be between 200 and {BackgroundRemovalService.MaxSide}.");
                    break;
                case "--overwrite":
                    o.Overwrite = true;
                    break;
                case "--models":
                    o.ModelFolder = Value();
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Unknown option {arg}.");
                    o.Inputs.Add(arg);
                    break;
            }
        }
        return o;
    }

    private static string OneOf(string option, string value, params string[] allowed) =>
        allowed.FirstOrDefault(a => a.Equals(value, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"{option} must be {string.Join(" or ", allowed)}.");
}
