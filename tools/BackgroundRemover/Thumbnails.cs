using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Imaging;
using SkiaSharp;

namespace BackgroundRemover;

/// <summary>Small previews for the cards, made with the same image library as the results (so WebP works without a Windows codec).</summary>
internal static class Thumbnails
{
    /// <summary>A frozen preview no longer than <paramref name="max"/> pixels, upright; null when the picture cannot be read.</summary>
    public static ImageSource? Make(byte[] data, int max)
    {
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(data));
            if (codec is null || (long)codec.Info.Width * codec.Info.Height > Pictures.MaxPixels) return null;
            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null) return null;
            using var upright = Pictures.Upright(decoded, codec.EncodedOrigin);
            var scale = Math.Min(1.0, (double)max / Math.Max(upright.Width, upright.Height));
            var info = new SKImageInfo(Math.Max(1, (int)(upright.Width * scale)), Math.Max(1, (int)(upright.Height * scale)),
                SKColorType.Rgba8888, SKAlphaType.Premul);
            using var small = upright.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (small is null) return null;
            using var image = SKImage.FromBitmap(small);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(png.ToArray());
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
