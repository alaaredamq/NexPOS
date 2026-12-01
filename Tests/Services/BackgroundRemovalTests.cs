using Application.Services.Products.Cutout;
using Xunit;

namespace Tests.Services;

/// <summary>
/// Background removal: the arithmetic on small made-up pictures (always), and the real model on a made-up product photo when the model file
/// is available (set <c>NEXPOS_RMBG_MODEL</c> to <c>birefnet-lite-512.onnx</c>; it is 190 MB, so it is not in the repository).
/// </summary>
public sealed class BackgroundRemovalTests
{
    [Fact]
    public void Box_mean_matches_a_plain_average_and_shrinks_at_the_borders()
    {
        const int w = 7, h = 5, r = 2;
        var rng = new Random(4);
        var a = Enumerable.Range(0, w * h).Select(_ => rng.NextDouble()).ToArray();
        var fast = CutoutMath.BoxMean(a, w, h, r);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var cells = (from yy in Enumerable.Range(y - r, 2 * r + 1)
                         from xx in Enumerable.Range(x - r, 2 * r + 1)
                         where yy >= 0 && yy < h && xx >= 0 && xx < w
                         select a[yy * w + xx]).ToList();
            Assert.Equal(cells.Average(), fast[y * w + x], 9);
        }
    }

    [Fact]
    public void Refining_never_eats_into_what_the_model_is_sure_is_the_product()
    {
        const int w = 40, h = 40;
        // A noisy photo, and a mask that is sure about a square in the middle.
        var rng = new Random(1);
        var rgb = Enumerable.Range(0, w * h * 3).Select(_ => (float)rng.NextDouble()).ToArray();
        var mask = new float[w * h];
        for (var y = 10; y < 30; y++)
        for (var x = 10; x < 30; x++)
            mask[y * w + x] = 0.99f;

        var alpha = CutoutMath.Refine(rgb, mask, w, h, 3);
        for (var i = 0; i < mask.Length; i++)
        {
            if (mask[i] > CutoutMath.SureForeground) Assert.True(alpha[i] >= mask[i]);
            if (mask[i] < CutoutMath.SureBackground) Assert.True(alpha[i] <= mask[i] + 1e-6);
        }
    }

    [Fact]
    public void The_border_loses_the_old_background_colour()
    {
        // A red product on a blue background with a half-transparent seam: the seam's own colour is a purple mix.
        const int w = 60, h = 20;
        var rgb = new float[w * h * 3];
        var alpha = new float[w * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var a = x < 28 ? 1f : x < 32 ? 0.5f : 0f;
            var i = y * w + x;
            alpha[i] = a;
            rgb[i * 3] = a;          // red where the product is
            rgb[i * 3 + 2] = 1 - a;  // blue where the background shows
        }

        var foreground = CutoutMath.EstimateForeground(rgb, alpha, w, h);
        var seam = (h / 2 * w + 30) * 3;
        Assert.True(foreground[seam] > 0.85f, $"red {foreground[seam]}");
        Assert.True(foreground[seam + 2] < 0.15f, $"blue {foreground[seam + 2]}");
    }

    [Fact]
    public void A_doubtful_cutout_says_why()
    {
        const int w = 20, h = 20;
        Assert.Equal(CutoutWarnings.LittleKept, CutoutMath.Check(new float[w * h], w, h));
        Assert.Equal(CutoutWarnings.NothingRemoved, CutoutMath.Check(Enumerable.Repeat(1f, w * h).ToArray(), w, h));

        // kept: a frame round the edges, the middle emptied (towers kept, the rocket between them lost)
        var frame = new float[w * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
            frame[y * w + x] = x < 5 || x >= 15 ? 1 : 0;
        Assert.Equal(CutoutWarnings.MiddleRemoved, CutoutMath.Check(frame, w, h));

        var centred = new float[w * h];
        for (var y = 4; y < 16; y++)
        for (var x = 4; x < 16; x++)
            centred[y * w + x] = 1;
        Assert.Null(CutoutMath.Check(centred, w, h));
    }

    [Fact]
    public void The_model_cuts_a_product_out_of_a_plain_photo()
    {
        var path = Environment.GetEnvironmentVariable("NEXPOS_RMBG_MODEL");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return; // the model is not part of the repository

        // A made-up product shot: a red can with a white label, standing on a warm grey backdrop with a soft gradient.
        const int w = 600, h = 450;
        var rgb = new float[w * h * 3];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (y * w + x) * 3;
            var shade = 0.78f - 0.15f * y / h;
            rgb[i] = shade + 0.04f;
            rgb[i + 1] = shade;
            rgb[i + 2] = shade - 0.05f;
            var dx = (x - 300) / 90f;
            if (Math.Abs(dx) < 1 && y > 90 && y < 380)
            {
                var light = 0.75f + 0.25f * (1 - dx * dx);
                var label = y > 190 && y < 280;
                rgb[i] = label ? 0.95f * light : 0.8f * light;
                rgb[i + 1] = label ? 0.95f * light : 0.08f * light;
                rgb[i + 2] = label ? 0.92f * light : 0.1f * light;
            }
        }

        using var session = BackgroundRemovalService.CreateSession(path);
        var (alpha, _, warning) = BackgroundRemovalService.Cut(session, rgb, w, h);

        Assert.Null(warning);
        Assert.True(alpha[235 * w + 300] > 0.9f, "the can's label is kept");
        Assert.True(alpha[120 * w + 300] > 0.9f, "the can's top is kept");
        Assert.True(alpha[20 * w + 20] < 0.1f, "the backdrop is removed");
        Assert.True(alpha[420 * w + 580] < 0.1f, "the floor is removed");
    }
}
