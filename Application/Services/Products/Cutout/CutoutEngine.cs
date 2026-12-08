using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace Application.Services.Products.Cutout;

/// <summary>
/// The background remover itself, with nothing of the POS around it: the model file, one cut, and pictures in and out.
/// <see cref="BackgroundRemovalService"/> uses it inside the POS, and tools/CoduoStudio links this file (with <see cref="CutoutMath"/>) to cut
/// photos on the owner's own PC, so both give the very same result.
/// </summary>
public static class CutoutEngine
{
    public const string ModelFileName = "birefnet-lite-512.onnx";

    /// <summary>The exact file this feature was tuned and checked against (revision-pinned; the hash is checked after download).</summary>
    public const string DefaultModelUrl =
        "https://huggingface.co/studioludens/birefnet-lite-512/resolve/962e67969ec6acec9c19fab76acee4f5e22e990c/onnx/model.onnx";

    public const string DefaultModelSha256 = "1cb0fb360dadd15af77c639085d77a9df67db0c64315560c3de005f676345ac2";
    public const long DefaultModelBytes = 191_877_254;

    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Std = [0.229f, 0.224f, 0.225f];

    public static InferenceSession CreateSession(string path)
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount - 1),
        };
        return new InferenceSession(path, options);
    }

    /// <summary>The whole cut on plain arrays: the model's mask, refined to full resolution, and the product's colours along its border.</summary>
    public static (float[] Alpha, float[] Foreground, string? Warning) Cut(InferenceSession session, float[] rgb, int w, int h)
    {
        var input = session.InputMetadata.First();
        var dims = input.Value.Dimensions;
        var size = dims.Length == 4 && dims[2] > 0 ? dims[2] : 512;

        // Model input: the photo squashed to size x size (bilinear), normalised like ImageNet, channels first.
        var tensor = new DenseTensor<float>([1, 3, size, size]);
        var small = ResizeRgb(rgb, w, h, size, size);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        for (var c = 0; c < 3; c++)
            tensor[0, c, y, x] = (small[(y * size + x) * 3 + c] - Mean[c]) / Std[c];

        using var results = session.Run([NamedOnnxValue.CreateFromTensor(input.Key, tensor)]);
        var output = results.First().AsEnumerable<float>().ToArray();
        // The export gives logits; an export that already gives 0..1 is left as it is.
        if (output.Any(v => v < -0.01f || v > 1.01f))
            for (var i = 0; i < output.Length; i++) output[i] = CutoutMath.Sigmoid(output[i]);

        var mask = CutoutMath.Upsample(output, size, size, w, h);
        var radius = Math.Max(2, (int)Math.Round(Math.Max(w, h) / 300.0));
        var alpha = CutoutMath.Refine(rgb, mask, w, h, radius);
        var foreground = CutoutMath.EstimateForeground(rgb, alpha, w, h);
        return (alpha, foreground, CutoutMath.Check(alpha, w, h));
    }

    /// <summary>
    /// Resize of an RGB array for the model's input. When shrinking, each channel is first averaged over about one target pixel, so the model
    /// sees a smooth picture rather than every third pixel (which would make fine patterns flicker into false edges).
    /// </summary>
    public static float[] ResizeRgb(float[] rgb, int sw, int sh, int dw, int dh)
    {
        var result = new float[dw * dh * 3];
        var channel = new double[sw * sh];
        var radius = (int)Math.Floor(Math.Max((double)sw / dw, (double)sh / dh) / 2);
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < sw * sh; i++) channel[i] = rgb[i * 3 + c];
            var smooth = radius > 0 ? CutoutMath.BoxMean(channel, sw, sh, radius) : channel;
            var scaled = CutoutMath.Upsample(Array.ConvertAll(smooth, v => (float)v), sw, sh, dw, dh);
            for (var i = 0; i < dw * dh; i++) result[i * 3 + c] = scaled[i];
        }
        return result;
    }

    // ---- pictures in and out ----------------------------------------------------------------------------

    /// <summary>The bitmap turned the way the camera held it (EXIF orientation).</summary>
    public static SKBitmap Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return source.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);
        float w = source.Width, h = source.Height;
        var (a, b, c, d, e, f) = origin switch
        {
            SKEncodedOrigin.TopRight => (-1f, 0f, w, 0f, 1f, 0f),
            SKEncodedOrigin.BottomRight => (-1f, 0f, w, 0f, -1f, h),
            SKEncodedOrigin.BottomLeft => (1f, 0f, 0f, 0f, -1f, h),
            SKEncodedOrigin.LeftTop => (0f, 1f, 0f, 1f, 0f, 0f),
            SKEncodedOrigin.RightTop => (0f, -1f, h, 1f, 0f, 0f),
            SKEncodedOrigin.RightBottom => (0f, -1f, h, -1f, 0f, w),
            SKEncodedOrigin.LeftBottom => (0f, 1f, 0f, -1f, 0f, w),
            _ => (1f, 0f, 0f, 0f, 1f, 0f),
        };
        canvas.SetMatrix(new SKMatrix(a, b, c, d, e, f, 0, 0, 1));
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        return result;
    }

    /// <summary>
    /// The photo at most <paramref name="maxSide"/> on its long side, as RGB in 0..1. A transparent picture is judged on white, as the owner
    /// sees it.
    /// </summary>
    public static (float[] Rgb, int W, int H) ToRgb(SKBitmap upright, int maxSide)
    {
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(upright.Width, upright.Height));
        var w = Math.Max(1, (int)Math.Round(upright.Width * scale));
        var h = Math.Max(1, (int)Math.Round(upright.Height * scale));
        using var rgba = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(rgba))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(upright);
            canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        var pixels = rgba.GetPixelSpan();
        var rgb = new float[w * h * 3];
        for (var i = 0; i < w * h; i++)
        for (var c = 0; c < 3; c++)
            rgb[i * 3 + c] = pixels[i * 4 + c] / 255f;
        return (rgb, w, h);
    }

    /// <summary>The cut-out product as a bitmap with transparency (unpremultiplied RGBA). The caller disposes it.</summary>
    public static SKBitmap ToBitmap(float[] foreground, float[] alpha, int w, int h)
    {
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var bytes = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            for (var c = 0; c < 3; c++) bytes[i * 4 + c] = (byte)Math.Clamp(foreground[i * 3 + c] * 255f + 0.5f, 0, 255);
            bytes[i * 4 + 3] = (byte)Math.Clamp(alpha[i] * 255f + 0.5f, 0, 255);
        }
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        return bitmap;
    }

    public static byte[] EncodePng(float[] foreground, float[] alpha, int w, int h)
    {
        using var bitmap = ToBitmap(foreground, alpha, w, h);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
