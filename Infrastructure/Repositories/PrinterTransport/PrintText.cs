using SkiaSharp;
using SkiaSharp.HarfBuzz;

// This project generates no assembly info, so the csproj item has no effect; TextRunsTests reads the runs directly.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]

namespace Infrastructure.Repositories.PrinterTransport;

/// <summary>The letters a piece of text is drawn with. Arabic in the text always uses the installed Arabic font at the same size; <c>BoldArabic</c> thickens it when the typeface itself is a bold one.</summary>
internal readonly record struct Ink(SKTypeface Typeface, float Size, bool Embolden = false, float Tracking = 0, bool BoldArabic = false);

/// <summary>
/// Draws text for paper: receipts, reports and barcode stickers. Skia and HarfBuzz each draw one direction at a time, so a text that mixes
/// Arabic with digits or Latin letters ("حليب 500 مل", "ل.ل 1350000.00") is cut into runs first and the runs are placed in reading order.
/// Shaping such a text in one go prints its digits backwards (005).
/// </summary>
internal sealed class TextPainter : IDisposable
{
    // MatchCharacter asks the OS font system for whichever installed font actually has Arabic glyphs (varies by machine and Windows
    // language pack) rather than betting on one hardcoded font name being present.
    private readonly SKTypeface _arabic = SKFontManager.Default.MatchCharacter(0x0627)
        ?? SKFontManager.Default.MatchFamily("Tahoma")
        ?? SKTypeface.Default;
    private readonly SKShaper _shaper;

    public TextPainter() => _shaper = new SKShaper(_arabic);

    public void Dispose()
    {
        _shaper.Dispose();
        _arabic.Dispose();
    }

    public float Measure(string? text, Ink ink)
        => string.IsNullOrEmpty(text) ? 0 : TextRuns.Visual(text).Sum(run => RunWidth(run, ink));

    /// <summary>Draws the text with its baseline at <paramref name="y"/>; <paramref name="x"/> is its left edge, middle or right edge by <paramref name="align"/>.</summary>
    public void Draw(SKCanvas canvas, string? text, float x, float y, SKTextAlign align, Ink ink, SKPaint paint)
    {
        if (string.IsNullOrEmpty(text)) return;

        var runs = TextRuns.Visual(text);
        if (align != SKTextAlign.Left)
        {
            var width = runs.Sum(run => RunWidth(run, ink));
            x -= align == SKTextAlign.Center ? width / 2 : width;
        }

        foreach (var run in runs)
        {
            using var font = FontFor(run, ink);
            if (run.RightToLeft)
                canvas.DrawShapedText(_shaper, run.Text, x, y, SKTextAlign.Left, font, paint);
            else if (ink.Tracking == 0)
                canvas.DrawText(run.Text, x, y, SKTextAlign.Left, font, paint);
            else
                DrawTracked(canvas, run.Text, x, y, font, ink.Tracking, paint);
            x += RunWidth(run, ink);
        }
    }

    private static void DrawTracked(SKCanvas canvas, string text, float x, float y, SKFont font, float tracking, SKPaint paint)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var letter = rune.ToString();
            canvas.DrawText(letter, x, y, SKTextAlign.Left, font, paint);
            x += font.MeasureText(letter) + tracking;
        }
    }

    private SKFont FontFor(TextRun run, Ink ink) => new(run.RightToLeft ? _arabic : ink.Typeface, ink.Size) { Embolden = ink.Embolden || (run.RightToLeft && ink.BoldArabic) };

    private float RunWidth(TextRun run, Ink ink)
    {
        using var font = FontFor(run, ink);
        if (run.RightToLeft) return _shaper.Shape(run.Text, font).Width;
        return ink.Tracking == 0
            ? font.MeasureText(run.Text)
            : run.Text.EnumerateRunes().Sum(r => font.MeasureText(r.ToString()) + ink.Tracking);
    }
}

/// <summary>A piece of text that reads in one direction.</summary>
internal readonly record struct TextRun(string Text, bool RightToLeft);

/// <summary>
/// Cuts a line into one-direction runs in the order they appear on paper, left to right. A small version of the Unicode bidirectional
/// rules, enough for names, amounts, dates and phone numbers. One deliberate difference: digit groups with spaces or dashes between them
/// ("01 234 567") stay together in their own order inside Arabic, as a phone number must.
/// </summary>
internal static class TextRuns
{
    private enum Dir { Neutral, Ltr, Rtl, Number }

    public static IReadOnlyList<TextRun> Visual(string text)
    {
        if (!EscPosBuilder.ContainsArabic(text)) return [new TextRun(text, false)];

        var dirs = new Dir[text.Length];
        for (var i = 0; i < text.Length; i++) dirs[i] = Classify(text[i]);
        JoinNumbers(text, dirs);

        var baseRtl = ReadsRightToLeft(text);

        // Levels: even reads left to right, odd right to left; a higher level sits inside a lower one.
        var levels = new int[text.Length];
        var lastStrongRtl = baseRtl;
        for (var i = 0; i < text.Length;)
        {
            if (dirs[i] == Dir.Neutral)
            {
                // Spaces and punctuation belong to both neighbours when those agree, otherwise to the line.
                var end = i;
                while (end < text.Length && dirs[end] == Dir.Neutral) end++;
                var rtl = baseRtl;
                if (i > 0 && end < text.Length)
                {
                    var after = dirs[end] == Dir.Rtl || (dirs[end] == Dir.Number && lastStrongRtl);
                    if (after == lastStrongRtl) rtl = after;
                }
                for (; i < end; i++) levels[i] = Level(rtl, baseRtl);
                continue;
            }

            if (dirs[i] == Dir.Number)
                levels[i] = lastStrongRtl ? 2 : Level(rtl: false, baseRtl);
            else
            {
                lastStrongRtl = dirs[i] == Dir.Rtl;
                levels[i] = Level(lastStrongRtl, baseRtl);
            }
            i++;
        }

        var runs = new List<(string Text, int Level)>();
        for (var start = 0; start < text.Length;)
        {
            var end = start + 1;
            while (end < text.Length && levels[end] == levels[start]) end++;
            runs.Add((text[start..end], levels[start]));
            start = end;
        }

        // From the innermost level out, turn around every stretch at that level or deeper.
        for (var level = runs.Max(r => r.Level); level > 0; level--)
        {
            for (var start = 0; start < runs.Count; start++)
            {
                if (runs[start].Level < level) continue;
                var end = start;
                while (end + 1 < runs.Count && runs[end + 1].Level >= level) end++;
                runs.Reverse(start, end - start + 1);
                start = end;
            }
        }

        return runs.Select(r => r.Level % 2 == 0 ? new TextRun(r.Text, false)
            : r.Text.Any(EscPosBuilder.IsArabic) ? new TextRun(r.Text, true)
            : new TextRun(Mirror(r.Text), false)).ToList();
    }

    /// <summary>
    /// Punctuation on its own inside Arabic, like the closing bracket of "(E)" after an Arabic name. The shaper cannot tell that it reads
    /// right to left without a letter beside it, so it is turned around here.
    /// </summary>
    private static string Mirror(string text) => string.Concat(text.Reverse().Select(c => c switch
    {
        '(' => ')', ')' => '(', '[' => ']', ']' => '[', '{' => '}', '}' => '{', '<' => '>', '>' => '<', '«' => '»', '»' => '«',
        _ => c,
    }));

    /// <summary>A line reads the way its first letter does.</summary>
    public static bool ReadsRightToLeft(string text)
        => text.Select(Classify).FirstOrDefault(d => d is Dir.Ltr or Dir.Rtl) == Dir.Rtl;

    private static int Level(bool rtl, bool baseRtl) => rtl ? 1 : baseRtl ? 2 : 0;

    private static Dir Classify(char c)
    {
        if (char.IsDigit(c)) return Dir.Number; // western and Arabic-Indic digits both read left to right
        if (EscPosBuilder.IsArabic(c)) return char.IsPunctuation(c) ? Dir.Neutral : Dir.Rtl;
        return char.IsLetter(c) || char.IsSurrogate(c) ? Dir.Ltr : Dir.Neutral;
    }

    /// <summary>Makes "1,350.00", "01 234 567", "2026-05-01", "-$5.00" and "11%" one number each.</summary>
    private static void JoinNumbers(string text, Dir[] dirs)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (dirs[i] != Dir.Number) continue;

            for (var k = i - 1; k >= 0 && dirs[k] == Dir.Neutral && IsSignOrCurrency(text, k); k--)
                dirs[k] = Dir.Number;

            if (i + 1 < text.Length && text[i + 1] == '%') dirs[i + 1] = Dir.Number;
            else if (i + 2 < text.Length && text[i + 1] is ' ' or '.' or ',' or ':' or '/' or '-' && dirs[i + 2] == Dir.Number)
                dirs[i + 1] = Dir.Number;
        }
    }

    /// <summary>A minus or plus starts a number only at the start of a word: in "Cola-5" it is a hyphen.</summary>
    private static bool IsSignOrCurrency(string text, int at)
        => text[at] is '+' or '-' ? at == 0 || text[at - 1] == ' ' : char.GetUnicodeCategory(text[at]) == System.Globalization.UnicodeCategory.CurrencySymbol;
}
