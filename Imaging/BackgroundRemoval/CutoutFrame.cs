using SkiaSharp;

namespace Imaging.BackgroundRemoval;

/// <summary>What goes behind the cut-out subject.</summary>
public enum CutoutBackground
{
    /// <summary>Plain white, saved as JPEG (what a menu or a till key shows anyway).</summary>
    White,

    /// <summary>Kept transparent, saved as PNG.</summary>
    Transparent,
}

/// <summary>The shape of the finished picture.</summary>
public enum CutoutShape
{
    /// <summary>The photo's own frame, only shrunk to the size asked.</summary>
    Keep,

    /// <summary>Square, the subject trimmed and centred with an even margin.</summary>
    Square,

    /// <summary>3:2, the subject trimmed and centred with an even margin.</summary>
    Wide,
}

/// <summary>How to finish a cutout: background, shape, and longest side in pixels.</summary>
public sealed record CutoutFrameOptions(CutoutBackground Background, CutoutShape Shape, int MaxSide)
{
    /// <summary>The file extension the finished picture is saved with (<c>.jpg</c> or <c>.png</c>).</summary>
    public string Extension => Background == CutoutBackground.Transparent ? ".png" : ".jpg";
}

/// <summary>
/// Turns the transparent PNG from <see cref="IBackgroundRemovalService.RemoveAsync"/> into a picture ready to use: on white or transparent,
/// in the photo's own frame or trimmed and centred, at a set size.
/// </summary>
public static class CutoutFrame
{
    /// <summary>Share of the width and of the height the subject may fill when it is centred.</summary>
    private const float FillWidth = 0.84f, FillHeight = 0.80f;

    /// <summary>The finished picture, encoded (JPEG on white, PNG when transparent); null when nothing visible is left.</summary>
    public static byte[]? Finish(byte[] cutoutPng, CutoutFrameOptions options)
    {
        using var cutout = SKBitmap.Decode(cutoutPng);
        if (cutout is null) return null;

        SKRectI source;
        SKRect dest;
        int width, height;
        if (options.Shape == CutoutShape.Keep)
        {
            if (OpaqueBox(cutout) is null) return null;
            source = new SKRectI(0, 0, cutout.Width, cutout.Height);
            var scale = Math.Min(1.0, (double)options.MaxSide / Math.Max(cutout.Width, cutout.Height));
            width = Math.Max(1, (int)Math.Round(cutout.Width * scale));
            height = Math.Max(1, (int)Math.Round(cutout.Height * scale));
            dest = new SKRect(0, 0, width, height);
        }
        else
        {
            if (OpaqueBox(cutout) is not { } box) return null;
            source = box;
            // As large as the subject allows without enlarging it, within the size asked.
            var aspect = options.Shape == CutoutShape.Wide ? 1.5 : 1.0;
            var needed = Math.Max(box.Width / FillWidth, box.Height / FillHeight * aspect);
            width = (int)Math.Round(Math.Clamp(needed, Math.Min(200, options.MaxSide), options.MaxSide));
            height = Math.Max(1, (int)Math.Round(width / aspect));
            var fit = Math.Min(Math.Min(width * FillWidth / box.Width, height * FillHeight / box.Height), 1f);
            float w = box.Width * fit, h = box.Height * fit;
            dest = SKRect.Create((width - w) / 2, (height - h) / 2, w, h);
        }

        using var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(result))
        {
            canvas.Clear(options.Background == CutoutBackground.White ? SKColors.White : SKColors.Transparent);
            using var image = SKImage.FromBitmap(cutout);
            canvas.DrawImage(image, source, dest, new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        using var final = SKImage.FromBitmap(result);
        using var data = options.Background == CutoutBackground.White
            ? final.Encode(SKEncodedImageFormat.Jpeg, 90)
            : final.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>The smallest box holding every pixel that is more than faintly visible; null when the cutout is empty.</summary>
    public static SKRectI? OpaqueBox(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height, minX = w, minY = h, maxX = -1, maxY = -1;
        // RGBA and BGRA both keep alpha in the fourth byte.
        var fourBytes = bitmap.ColorType is SKColorType.Rgba8888 or SKColorType.Bgra8888;
        var pixels = fourBytes ? bitmap.GetPixelSpan() : default;
        var stride = bitmap.RowBytes;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var alpha = fourBytes ? pixels[y * stride + x * 4 + 3] : bitmap.GetPixel(x, y).Alpha;
            if (alpha <= 10) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        return maxX < 0 ? null : new SKRectI(minX, minY, maxX + 1, maxY + 1);
    }
}
