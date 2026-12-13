using Core.Printing;
using SkiaSharp;

namespace Infrastructure.Repositories.PrinterTransport;

/// <summary>A measured piece of the slip: how much paper it takes and how to draw it with its top at a given height.</summary>
internal sealed record PrintBlock(float Height, Action<SKCanvas, float> Draw);

/// <summary>
/// Draws document lines onto a canvas laid out in printer dots (<see cref="PaperWidth"/> across). The receipt image, the settings page's
/// preview and the PDF all go through this, so they look exactly like the slip. A line with a <see cref="PrintLook"/> is drawn by it and
/// wraps when it is too long; a plain line keeps its fixed height and shrinks instead.
/// </summary>
internal sealed class PrintRenderer : IDisposable
{
    public const int PaperWidth = 576;
    public const float Margin = 16f;

    private const float NormalFontSize = 26f;
    private const float HeaderFontSize = 40f;
    private const float MinFontSize = 16f;
    private const float LineSpacing = 1.4f;
    private const float UsableWidth = PaperWidth - Margin * 2;
    private const float ColumnGap = 12f;

    private static readonly SKTypeface Plain = SKTypeface.Default;
    private static readonly Dictionary<(PrintFont, bool, bool), SKTypeface> Typefaces = [];

    private readonly TextPainter _text = new();
    private readonly SKPaint _black = new() { Color = SKColors.Black, IsAntialias = true };
    private readonly SKPaint _white = new() { Color = SKColors.White, IsAntialias = true };
    private readonly SKPaint _rule = new() { Color = SKColors.Black, StrokeWidth = 2, IsAntialias = true };

    public void Dispose()
    {
        _text.Dispose();
        _black.Dispose();
        _white.Dispose();
        _rule.Dispose();
    }

    public IReadOnlyList<PrintBlock> Layout(IEnumerable<PrintLine> lines) => lines.Select(Block).ToList();

    private PrintBlock Block(PrintLine line) => line switch
    {
        { Look: null } => PlainBlock(line),
        { Cells: { } cells } => CellsBlock(cells, line.Look),
        { Kind: PrintLineKind.Separator } => RuleBlock(line.Look),
        _ => TextBlock(line, line.Look),
    };

    // ---- plain lines: every report, and the Classic receipt ---------------------------------------------------------

    private PrintBlock PlainBlock(PrintLine line)
    {
        switch (line.Kind)
        {
            case PrintLineKind.Separator:
                return new(NormalFontSize * 0.7f, (canvas, y) =>
                    canvas.DrawLine(Margin, y + NormalFontSize * 0.35f, PaperWidth - Margin, y + NormalFontSize * 0.35f, _rule));
            case PrintLineKind.Spacer:
                return new(NormalFontSize * 0.6f, (_, _) => { });
        }

        var boxSize = line.Kind == PrintLineKind.Header ? HeaderFontSize : NormalFontSize;
        var ink = new Ink(Plain, boxSize, line.Kind == PrintLineKind.Bold);

        // Shrink (both columns together) until the line fits the paper, rather than letting a long product name run off the edge.
        while (ink.Size > MinFontSize &&
               _text.Measure(line.Text, ink) + (line.Right != null ? ColumnGap + _text.Measure(line.Right, ink) : 0) > UsableWidth)
            ink = ink with { Size = ink.Size - 1 };

        return new(boxSize * LineSpacing, (canvas, y) =>
        {
            var baseline = y + boxSize; // the letters sit at the bottom of this line's box
            if (line.Right != null)
            {
                _text.Draw(canvas, line.Text, Margin, baseline, SKTextAlign.Left, ink, _black);
                _text.Draw(canvas, line.Right, PaperWidth - Margin, baseline, SKTextAlign.Right, ink, _black);
            }
            else
                DrawAligned(canvas, line.Text, line.Align, Margin, PaperWidth - Margin, baseline, ink, _black);
        });
    }

    // ---- styled lines -----------------------------------------------------------------------------------------------

    private PrintBlock TextBlock(PrintLine line, PrintLook look)
    {
        var ink = InkOf(look, look.Size, look.Bold);
        var rightInk = InkOf(look, look.RightSize ?? look.Size, look.RightBold ?? look.Bold);
        var rightWidth = 0f;
        if (line.Right != null)
        {
            rightInk = Shrink(line.Right, rightInk, UsableWidth * (line.Text.Length == 0 ? 1f : 0.62f));
            rightWidth = _text.Measure(line.Right, rightInk);
        }

        (ink, var rows) = Wrap(line.Text, ink, UsableWidth - (line.Right != null ? rightWidth + ColumnGap : 0));
        // The amount stands by the first line of a long name; a dotted leader runs from its last.
        var rightRow = look.Leader ? rows.Count - 1 : 0;

        var leftHeight = look.Size * look.Spacing;
        var rightHeight = Math.Max(leftHeight, rightInk.Size * look.Spacing);
        float RowHeight(int row) => line.Right != null && row == rightRow ? rightHeight : leftHeight;
        var body = MathF.Ceiling(Enumerable.Range(0, rows.Count).Sum(RowHeight) + look.Pad * 2);

        return new(look.Before + body + look.After, (canvas, y) =>
        {
            y += look.Before;
            var paint = look.Inverse ? _white : _black;
            if (look.Inverse) canvas.DrawRect(0, y, PaperWidth, body, _black);

            y += look.Pad;
            for (var i = 0; i < rows.Count; i++)
            {
                var height = RowHeight(i);
                var biggest = line.Right != null && i == rightRow ? Math.Max(ink.Size, rightInk.Size) : ink.Size;
                var baseline = Baseline(y, height, biggest);
                if (line.Right == null)
                    DrawAligned(canvas, rows[i], line.Align, Margin, PaperWidth - Margin, baseline, ink, paint);
                else
                {
                    _text.Draw(canvas, rows[i], Margin, baseline, SKTextAlign.Left, ink, paint);
                    if (i == rightRow)
                    {
                        _text.Draw(canvas, line.Right, PaperWidth - Margin, baseline, SKTextAlign.Right, rightInk, paint);
                        if (look.Leader)
                            Dots(canvas, Margin + _text.Measure(rows[i], ink) + 8, PaperWidth - Margin - rightWidth - 8, baseline - 2, 1.6f, 9f);
                    }
                }
                y += height;
            }
        });
    }

    private PrintBlock RuleBlock(PrintLook look)
    {
        const float gap = 4f;
        var height = look.Rule switch
        {
            PrintRule.Double => look.Thickness * 2 + gap,
            PrintRule.Ornament => 14f,
            _ => look.Thickness,
        };

        return new(look.Before + height + look.After, (canvas, y) =>
        {
            y += look.Before;
            const float left = Margin, right = PaperWidth - Margin;
            switch (look.Rule)
            {
                case PrintRule.Double:
                    canvas.DrawRect(left, y, UsableWidth, look.Thickness, _black);
                    canvas.DrawRect(left, y + look.Thickness + gap, UsableWidth, look.Thickness, _black);
                    break;
                case PrintRule.Dashed:
                    for (var x = left; x < right; x += 16)
                        canvas.DrawRect(x, y, Math.Min(10, right - x), look.Thickness, _black);
                    break;
                case PrintRule.Dotted:
                    Dots(canvas, left, right, y + look.Thickness / 2, look.Thickness, look.Thickness * 4);
                    break;
                case PrintRule.Ornament:
                    const float middle = PaperWidth / 2f, half = 7f;
                    var centre = y + half;
                    canvas.DrawRect(left, centre - 1, middle - 24 - left, 2, _black);
                    canvas.DrawRect(middle + 24, centre - 1, right - middle - 24, 2, _black);
                    using (var diamond = new SKPathBuilder())
                    {
                        diamond.MoveTo(middle, centre - half);
                        diamond.LineTo(middle + half, centre);
                        diamond.LineTo(middle, centre + half);
                        diamond.LineTo(middle - half, centre);
                        diamond.Close();
                        using var path = diamond.Detach();
                        canvas.DrawPath(path, _black);
                    }
                    break;
                default:
                    canvas.DrawRect(left, y, UsableWidth, look.Thickness, _black);
                    break;
            }
        });
    }

    private PrintBlock CellsBlock(IReadOnlyList<PrintCell> cells, PrintLook look)
    {
        const float side = 8f, border = 2f;
        var rowHeight = look.Size * look.Spacing;

        // Names wrap inside their column; a number must stay whole, so it shrinks.
        var left = Margin;
        var columns = cells.Select(cell =>
        {
            var start = left;
            left += cell.Width * UsableWidth;
            var ink = InkOf(look, look.Size, look.Bold || cell.Bold);
            var room = left - start - side * 2;
            var (fitted, rows) = cell.Align == PrintAlign.Left ? Wrap(cell.Text, ink, room) : (Shrink(cell.Text, ink, room), [cell.Text]);
            return (cell.Align, Start: start, End: left, Ink: fitted, Rows: rows);
        }).ToList();
        var body = MathF.Ceiling(columns.Max(c => c.Rows.Count) * rowHeight + look.Pad * 2);

        return new(look.Before + body + look.After, (canvas, y) =>
        {
            y += look.Before;
            var paint = look.Inverse ? _white : _black;
            if (look.Inverse) canvas.DrawRect(Margin, y, UsableWidth, body, _black);

            foreach (var column in columns)
            {
                var top = y + look.Pad;
                foreach (var row in column.Rows)
                {
                    DrawAligned(canvas, row, column.Align, column.Start + side, column.End - side, Baseline(top, rowHeight, look.Size), column.Ink, paint);
                    top += rowHeight;
                }
            }

            // Each border sits on the edge two rows share, so stacked rows read as one table.
            if (!look.Grid) return;
            canvas.DrawRect(Margin, y - border / 2, UsableWidth, border, _black);
            canvas.DrawRect(Margin, y + body - border / 2, UsableWidth, border, _black);
            canvas.DrawRect(Margin, y, border, body, _black);
            foreach (var column in columns) canvas.DrawRect(column.End - border, y, border, body, _black);
        });
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Arabic text is right-aligned in a left-aligned line: it still starts from the right edge and reads right to left, as a receipt in an
    /// Arabic shop is laid out.
    /// </summary>
    private void DrawAligned(SKCanvas canvas, string text, PrintAlign align, float left, float right, float baseline, Ink ink, SKPaint paint)
    {
        if (align == PrintAlign.Left && TextRuns.ReadsRightToLeft(text)) align = PrintAlign.Right;
        var (x, skAlign) = align switch
        {
            PrintAlign.Center => ((left + right) / 2, SKTextAlign.Center),
            PrintAlign.Right => (right, SKTextAlign.Right),
            _ => (left, SKTextAlign.Left),
        };
        _text.Draw(canvas, text, x, baseline, skAlign, ink, paint);
    }

    /// <summary>Where the letters stand so that capitals and digits look centred in the line's height.</summary>
    private static float Baseline(float top, float height, float size) => MathF.Round(top + height / 2 + size * 0.35f);

    private Ink Shrink(string text, Ink ink, float width)
    {
        while (ink.Size > MinFontSize && _text.Measure(text, ink) > width) ink = ink with { Size = ink.Size - 1 };
        return ink;
    }

    /// <summary>Breaks the text at its spaces. A single word wider than the room first shrinks the whole text, then is cut between letters.</summary>
    private (Ink Ink, List<string> Rows) Wrap(string text, Ink ink, float width)
    {
        if (_text.Measure(text, ink) <= width) return (ink, [text]);

        var indent = text[..(text.Length - text.TrimStart().Length)];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return (ink, [""]);
        ink = words.Aggregate(ink, (current, word) => Shrink(word, current, width));

        var rows = new List<string>();
        var row = indent;
        var empty = true;
        foreach (var next in words)
        {
            var word = next;
            if (!empty && _text.Measure($"{row} {word}", ink) > width)
            {
                rows.Add(row);
                (row, empty) = (indent, true);
            }
            while (empty && word.Length > 1 && _text.Measure(row + word, ink) > width)
            {
                var keep = word.Length - 1;
                while (keep > 1 && _text.Measure(row + word[..keep], ink) > width) keep--;
                rows.Add(row + word[..keep]);
                word = word[keep..];
            }
            row = empty ? row + word : $"{row} {word}";
            empty = false;
        }
        rows.Add(row);
        return (ink, rows);
    }

    private void Dots(SKCanvas canvas, float from, float to, float y, float radius, float step)
    {
        // On one shared grid, so the dots of every row line up down the slip.
        for (var x = MathF.Ceiling(from / step) * step; x <= to; x += step)
            canvas.DrawCircle(x, y, radius, _black);
    }

    private static Ink InkOf(PrintLook look, float size, bool bold)
        => new(TypefaceOf(look.Font, bold, look.Italic), size, Tracking: look.Tracking, BoldArabic: bold || look.Font == PrintFont.Heavy);

    /// <summary>Fonts that come with Windows. A missing one falls back to the default font, so the slip still prints.</summary>
    private static SKTypeface TypefaceOf(PrintFont font, bool bold, bool italic)
    {
        lock (Typefaces)
        {
            if (Typefaces.TryGetValue((font, bold, italic), out var known)) return known;
            var weight = font == PrintFont.Heavy ? SKFontStyleWeight.Black : bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
            var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
            string[] families = font switch
            {
                PrintFont.Serif => ["Georgia", "Times New Roman"],
                PrintFont.Heavy => ["Segoe UI", "Arial Black"],
                PrintFont.Mono => ["Consolas", "Courier New"],
                _ => ["Segoe UI", "Arial"],
            };
            var match = families.Select(f => SKFontManager.Default.MatchFamily(f, new SKFontStyle(weight, SKFontStyleWidth.Normal, slant))).FirstOrDefault(t => t != null);
            return Typefaces[(font, bold, italic)] = match ?? Plain;
        }
    }
}
