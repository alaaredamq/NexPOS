namespace Application.Services.Products.Cutout;

/// <summary>
/// The image arithmetic behind background removal, kept free of any image library so it can be tested on plain arrays.
/// <list type="number">
/// <item>The model's low-resolution mask is scaled up to the photo (<see cref="Upsample"/>).</item>
/// <item>A guided filter (He et al.) snaps the mask's edges to the photo's own edges at full resolution, so hair, steam and thin handles keep
///   their detail instead of the model's blur (<see cref="Refine"/>). The filter may only soften the border: what the model is sure is the
///   product stays fully kept, and what it is sure is background stays gone, so refining can never eat into the item.</item>
/// <item>"Blur fusion" foreground estimation (Germer et al., 2021) takes the old background's colour out of the semi-transparent border, so
///   a product cut from a brown table shows no brown halo on white (<see cref="EstimateForeground"/>).</item>
/// </list>
/// Images are row-major: <c>rgb[(y * width + x) * 3 + c]</c> in 0..1, masks <c>alpha[y * width + x]</c> in 0..1.
/// </summary>
public static class CutoutMath
{
    /// <summary>Above this the model is sure a pixel is the product; it is kept whole whatever the filter says.</summary>
    public const float SureForeground = 0.95f;

    /// <summary>Below this the model is sure a pixel is background.</summary>
    public const float SureBackground = 0.02f;

    public static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-x));

    /// <summary>Bilinear scaling of a mask (pixel centres aligned, like image libraries do).</summary>
    public static float[] Upsample(float[] mask, int sw, int sh, int dw, int dh)
    {
        var result = new float[dw * dh];
        var sx = (double)sw / dw;
        var sy = (double)sh / dh;
        for (var y = 0; y < dh; y++)
        {
            var fy = Math.Clamp((y + 0.5) * sy - 0.5, 0, sh - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(y0 + 1, sh - 1);
            var ty = (float)(fy - y0);
            for (var x = 0; x < dw; x++)
            {
                var fx = Math.Clamp((x + 0.5) * sx - 0.5, 0, sw - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(x0 + 1, sw - 1);
                var tx = (float)(fx - x0);
                var top = mask[y0 * sw + x0] * (1 - tx) + mask[y0 * sw + x1] * tx;
                var bottom = mask[y1 * sw + x0] * (1 - tx) + mask[y1 * sw + x1] * tx;
                result[y * dw + x] = top * (1 - ty) + bottom * ty;
            }
        }
        return result;
    }

    /// <summary>Mean over a (2r+1)² window, shrinking at the borders (summed-area table, so the cost does not depend on r).</summary>
    public static double[] BoxMean(double[] a, int w, int h, int r)
    {
        var sat = new double[(w + 1) * (h + 1)];
        for (var y = 0; y < h; y++)
        {
            double row = 0;
            for (var x = 0; x < w; x++)
            {
                row += a[y * w + x];
                sat[(y + 1) * (w + 1) + x + 1] = sat[y * (w + 1) + x + 1] + row;
            }
        }

        var result = new double[w * h];
        for (var y = 0; y < h; y++)
        {
            var y0 = Math.Max(0, y - r);
            var y1 = Math.Min(h, y + r + 1);
            for (var x = 0; x < w; x++)
            {
                var x0 = Math.Max(0, x - r);
                var x1 = Math.Min(w, x + r + 1);
                var sum = sat[y1 * (w + 1) + x1] - sat[y0 * (w + 1) + x1] - sat[y1 * (w + 1) + x0] + sat[y0 * (w + 1) + x0];
                result[y * w + x] = sum / ((y1 - y0) * (x1 - x0));
            }
        }
        return result;
    }

    /// <summary>
    /// The mask with its edges snapped to the photo (grey-level guided filter, radius <paramref name="r"/>), then clamped so the model's sure
    /// product and sure background are left as the model said.
    /// </summary>
    public static float[] Refine(float[] rgb, float[] mask, int w, int h, int r, double eps = 1e-4)
    {
        var n = w * h;
        var guide = new double[n];
        var p = new double[n];
        for (var i = 0; i < n; i++)
        {
            guide[i] = (rgb[i * 3] + rgb[i * 3 + 1] + rgb[i * 3 + 2]) / 3.0;
            p[i] = mask[i];
        }

        var gp = new double[n];
        var gg = new double[n];
        for (var i = 0; i < n; i++)
        {
            gp[i] = guide[i] * p[i];
            gg[i] = guide[i] * guide[i];
        }

        var meanG = BoxMean(guide, w, h, r);
        var meanP = BoxMean(p, w, h, r);
        var meanGp = BoxMean(gp, w, h, r);
        var meanGg = BoxMean(gg, w, h, r);
        var a = new double[n];
        var b = new double[n];
        for (var i = 0; i < n; i++)
        {
            var variance = Math.Max(meanGg[i] - meanG[i] * meanG[i], 0);
            var covariance = meanGp[i] - meanG[i] * meanP[i];
            a[i] = covariance / (variance + eps);
            b[i] = meanP[i] - a[i] * meanG[i];
        }

        var meanA = BoxMean(a, w, h, r);
        var meanB = BoxMean(b, w, h, r);
        var result = new float[n];
        for (var i = 0; i < n; i++)
        {
            var value = (float)Math.Clamp(meanA[i] * guide[i] + meanB[i], 0, 1);
            if (mask[i] > SureForeground) value = Math.Max(value, mask[i]);
            else if (mask[i] < SureBackground) value = Math.Min(value, mask[i]);
            result[i] = value;
        }
        return result;
    }

    /// <summary>The product's own colours in the border, without the old background mixed in (two passes: a wide one, then a fine one).</summary>
    public static float[] EstimateForeground(float[] rgb, float[] alpha, int w, int h)
    {
        var first = FusionPass(rgb, rgb, alpha, w, h, 90);
        return FusionPass(rgb, first, alpha, w, h, 6);
    }

    private static float[] FusionPass(float[] image, float[] foreground, float[] alpha, int w, int h, int r)
    {
        var n = w * h;
        var weightF = new double[n];
        var weightB = new double[n];
        for (var i = 0; i < n; i++)
        {
            weightF[i] = alpha[i];
            weightB[i] = 1 - alpha[i];
        }
        var sumWeightF = BoxMean(weightF, w, h, r);
        var sumWeightB = BoxMean(weightB, w, h, r);

        var result = new float[n * 3];
        var channelF = new double[n];
        var channelB = new double[n];
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < n; i++)
            {
                channelF[i] = foreground[i * 3 + c] * alpha[i];
                channelB[i] = image[i * 3 + c] * (1 - alpha[i]);
            }
            var blurF = BoxMean(channelF, w, h, r);
            var blurB = BoxMean(channelB, w, h, r);
            for (var i = 0; i < n; i++)
            {
                var f = blurF[i] / (sumWeightF[i] + 1e-5);
                var bg = blurB[i] / (sumWeightB[i] + 1e-5);
                var a = alpha[i];
                result[i * 3 + c] = (float)Math.Clamp(f + a * (image[i * 3 + c] - a * f - (1 - a) * bg), 0, 1);
            }
        }
        return result;
    }

    /// <summary>
    /// Why a cutout may not be what the owner wanted, or null when it looks right. Product photos have the product in the middle and take a
    /// fair part of the frame; a cutout that kept almost nothing, removed nothing, or emptied the middle is shown with a warning.
    /// </summary>
    public static string? Check(float[] alpha, int w, int h)
    {
        var kept = 0;
        for (var i = 0; i < alpha.Length; i++) if (alpha[i] > 0.5f) kept++;
        var share = (double)kept / alpha.Length;
        if (share < 0.03) return CutoutWarnings.LittleKept;
        if (share > 0.97) return CutoutWarnings.NothingRemoved;

        double middle = 0;
        var count = 0;
        for (var y = (int)(h * 0.3); y < (int)Math.Ceiling(h * 0.7); y++)
        for (var x = (int)(w * 0.3); x < (int)Math.Ceiling(w * 0.7); x++)
        {
            middle += alpha[y * w + x];
            count++;
        }
        return count > 0 && middle / count < 0.2 ? CutoutWarnings.MiddleRemoved : null;
    }
}

/// <summary>The warnings a cutout can carry (the API's <c>warning</c> values).</summary>
public static class CutoutWarnings
{
    /// <summary>Almost everything was removed: the product may have been taken for background.</summary>
    public const string LittleKept = "little_kept";

    /// <summary>Almost nothing was removed: the photo may have no clear background (or the product fills it).</summary>
    public const string NothingRemoved = "nothing_removed";

    /// <summary>The middle of the photo, where the product usually is, was removed.</summary>
    public const string MiddleRemoved = "middle_removed";
}
