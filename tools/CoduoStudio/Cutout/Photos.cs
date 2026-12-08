using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Application.Services.Products.Cutout;
using Microsoft.ML.OnnxRuntime;
using SkiaSharp;

namespace CoduoStudio.Cutout;

internal enum CutState { Waiting, Working, Done, Warning, Failed }

/// <summary>What goes behind the product in the saved file.</summary>
internal enum Backdrop { Transparent, White, Colour }

/// <summary>How the product sits in the saved picture.</summary>
internal enum Framing { AsShot, Square, Roomy }

/// <summary>The choices on the Output card, read once per photo when it is saved.</summary>
internal sealed record OutputOptions(Backdrop Backdrop, Color Colour, Framing Framing, string? Folder)
{
    public SKColor? Fill => Backdrop switch
    {
        Backdrop.White => SKColors.White,
        Backdrop.Colour => new SKColor(Colour.R, Colour.G, Colour.B),
        _ => null,
    };

    public string Extension => Backdrop == Backdrop.Transparent ? ".png" : ".jpg";
}

/// <summary>One photo in the list.</summary>
internal sealed class CutItem(string source)
{
    public string Source { get; } = source;
    public string Name => Path.GetFileName(Source);
    public CutState State { get; set; }
    public string? Message { get; set; }
    public string? Output { get; set; }

    /// <summary>The choices the saved file was made with (to offer saving again when they change).</summary>
    public OutputOptions? SavedWith { get; set; }

    /// <summary>The cut-out at work size, kept in the temp folder so a new background or framing can be saved without cutting again.</summary>
    public string? Cutout { get; set; }

    public Bitmap? Thumb { get; set; }
    public Size Pixels { get; set; }
}

/// <summary>Reading, cutting and saving photos (all off the UI thread).</summary>
internal static class Photos
{
    /// <summary>Photos are cut at most this size on their long side: plenty for a menu, a shop or a marketplace.</summary>
    public const int WorkSide = 2048;

    public static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp"];

    public static bool IsPhoto(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The photo turned the way it was taken.</summary>
    public static SKBitmap LoadUpright(string path)
    {
        using var data = SKData.Create(path) ?? throw new InvalidDataException("The file could not be opened.");
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Not a picture this app can read.");
        if ((long)codec.Info.Width * codec.Info.Height > 80_000_000) throw new InvalidDataException("The picture is too big.");
        using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidDataException("The picture could not be read.");
        return CutoutEngine.Upright(decoded, codec.EncodedOrigin);
    }

    /// <summary>Cuts one photo: the cut-out goes to <paramref name="tempFolder"/>, the finished picture where the options say.</summary>
    public static (string Cutout, string Output, string? Warning) Cut(CutItem item, InferenceSession session, OutputOptions options, string tempFolder)
    {
        using var upright = LoadUpright(item.Source);
        var (rgb, w, h) = CutoutEngine.ToRgb(upright, WorkSide);
        var (alpha, foreground, warning) = CutoutEngine.Cut(session, rgb, w, h);

        Directory.CreateDirectory(tempFolder);
        var cutout = Path.Combine(tempFolder, Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(cutout, CutoutEngine.EncodePng(foreground, alpha, w, h));
        return (cutout, Save(item, cutout, options), warning);
    }

    /// <summary>Writes the finished picture from a kept cut-out, with the current background and framing.</summary>
    public static string Save(CutItem item, string cutout, OutputOptions options)
    {
        using var cut = SKBitmap.Decode(cutout) ?? throw new InvalidDataException("The cut-out could not be read back.");
        using var final = Compose(cut, options.Framing, options.Fill);
        using var image = SKImage.FromBitmap(final);
        using var encoded = options.Fill is null ? image.Encode(SKEncodedImageFormat.Png, 100) : image.Encode(SKEncodedImageFormat.Jpeg, 92);

        var folder = options.Folder ?? Path.Combine(Path.GetDirectoryName(item.Source)!, "cutouts");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, Path.GetFileNameWithoutExtension(item.Source) + options.Extension);
        using (var file = File.Create(target)) encoded.SaveTo(file);
        return target;
    }

    /// <summary>The cut-out on its background, as shot or centred on a square with a margin.</summary>
    public static SKBitmap Compose(SKBitmap cut, Framing framing, SKColor? fill)
    {
        int x = 0, y = 0;
        var width = cut.Width;
        var height = cut.Height;
        if (framing != Framing.AsShot)
        {
            var box = Bounds(cut) ?? new SKRectI(0, 0, cut.Width, cut.Height);
            var margin = framing == Framing.Square ? 0.06 : 0.16;
            var side = (int)Math.Ceiling(Math.Max(box.Width, box.Height) / (1 - 2 * margin));
            width = height = Math.Max(side, 16);
            x = (width - box.Width) / 2 - box.Left;
            y = (height - box.Height) / 2 - box.Top;
        }

        var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        canvas.Clear(fill ?? SKColors.Transparent);
        using var image = SKImage.FromBitmap(cut);
        canvas.DrawImage(image, x, y, new SKSamplingOptions(SKFilterMode.Nearest));
        return result;
    }

    /// <summary>The box around everything that is kept (alpha above about 4 %); null when nothing is.</summary>
    private static SKRectI? Bounds(SKBitmap cut)
    {
        using var rgba = cut.Copy(SKColorType.Rgba8888);
        var pixels = rgba.GetPixelSpan();
        var stride = rgba.RowBytes;
        int left = rgba.Width, top = rgba.Height, right = -1, bottom = -1;
        for (var y = 0; y < rgba.Height; y++)
        for (var x = 0; x < rgba.Width; x++)
        {
            if (pixels[y * stride + x * 4 + 3] <= 10) continue;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        return right < 0 ? null : new SKRectI(left, top, right + 1, bottom + 1);
    }

    /// <summary>A Skia bitmap as a GDI+ bitmap no longer than <paramref name="maxSide"/>, for the screen.</summary>
    public static Bitmap ToScreen(SKBitmap source, int maxSide)
    {
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(source.Width, source.Height));
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var scaled = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(scaled))
        {
            canvas.Clear(SKColors.Transparent);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var row = new byte[w * 4];
            for (var y = 0; y < h; y++)
            {
                Marshal.Copy(scaled.GetPixels() + y * scaled.RowBytes, row, 0, row.Length);
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }
}
