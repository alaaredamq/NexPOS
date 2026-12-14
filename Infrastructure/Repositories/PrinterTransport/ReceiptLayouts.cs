using Core.Printing;

namespace Infrastructure.Repositories.PrinterTransport;

/// <summary>
/// The receipt styles (<see cref="ReceiptStyles"/>): each turns the same <see cref="ReceiptContent"/> into printable lines. Sizes are in
/// printer dots, 8 per mm; nothing goes under 20 (2.5 mm), which is as small as a thermal head prints cleanly. Black and white only.
/// Each style has one typeface and one thing it is remembered by; weight and size do the rest, not ornament.
/// To add a style: a name in <see cref="ReceiptStyles"/>, a layout here, and its label in the settings page.
/// </summary>
internal static class ReceiptLayouts
{
    public static List<PrintLine> Build(ReceiptContent content, string? style) => ReceiptStyles.Normalize(style) switch
    {
        ReceiptStyles.Modern => Modern(content),
        ReceiptStyles.Bold => Bold(content),
        ReceiptStyles.Elegant => Elegant(content),
        ReceiptStyles.Compact => Compact(content),
        ReceiptStyles.Table => Table(content),
        _ => Classic(content),
    };

    /// <summary>Plain lines only, so a receipt in codepage 437 letters still goes out as text. This is the layout every receipt had before styles.</summary>
    public static List<PrintLine> Classic(ReceiptContent c)
    {
        var lines = new List<PrintLine> { PrintLine.Header(c.StoreName ?? "RECEIPT") };
        lines.AddRange(c.Address.Select(PrintLine.Centered));
        if (c.Phone != null) lines.Add(PrintLine.Centered($"Phone: {c.Phone}"));
        if (c.TaxNumber != null) lines.Add(PrintLine.Centered($"{c.TaxNumber.Label}: {c.TaxNumber.Value}"));

        lines.Add(PrintLine.Separator());
        lines.AddRange(c.Meta.Select(Row));

        lines.Add(PrintLine.Separator());
        foreach (var item in c.Items)
        {
            lines.Add(PrintLine.Bold(item.Name));
            lines.Add(PrintLine.Row($"  {item.Quantity} x {item.UnitPrice}", item.Total));
            if (item.Discount != null) lines.Add(PrintLine.Row("  Discount", item.Discount));
        }

        lines.Add(PrintLine.Separator());
        lines.AddRange(c.Sums.Select(Row));
        lines.Add(PrintLine.Row("TOTAL:", c.Total, bold: true));
        lines.AddRange(c.Vat.Select(Row));
        lines.AddRange(c.VatNotes.Select(PrintLine.Centered));

        lines.Add(PrintLine.Separator());
        lines.AddRange(c.Payments.Select(Row));

        lines.Add(PrintLine.Spacer());
        if (c.Thanks != null) lines.Add(PrintLine.Centered(c.Thanks));
        lines.AddRange(c.Footer.Select(PrintLine.Centered));
        return lines;

        static PrintLine Row(ReceiptRow row) => PrintLine.Row($"{row.Label}:", row.Value);
    }

    /// <summary>A road sign: one DIN face, everything from one side, and the amount to pay as the biggest thing on the paper.</summary>
    private static List<PrintLine> Modern(ReceiptContent c)
    {
        var small = new PrintLook { Font = PrintFont.Din, Size = 23 };
        var value = small with { RightBold = true };
        PrintLine Side(string text, PrintLook look) => OnNameSide(c, text, look);
        var lines = new List<PrintLine>
        {
            Side(c.StoreName ?? "Receipt", new() { Font = PrintFont.Din, Size = 76, Bold = true, Fit = true, Spacing = 1.05f, After = 10 }),
        };
        lines.AddRange(StoreLines(c).Select(t => Side(t, small)));

        lines.AddRange(c.Meta.Select((r, i) => Row(r, i == 0 ? value with { Before = 26 } : value)));
        lines.Add(Rule(new() { Thickness = 8, Before = 14, After = 10 }));

        foreach (var item in c.Items)
        {
            lines.Add(Row(item.Name, item.Total, new() { Font = PrintFont.Din, Size = 28, Bold = true, Spacing = 1.2f, Before = 10 }));
            lines.Add(Text($"{item.Quantity} x {item.UnitPrice}", small));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, small));
        }

        lines.Add(Rule(new() { Before = 18, After = 10 }));
        lines.AddRange(c.Sums.Select(r => Row(r, small)));
        lines.Add(Row("Total", c.Total, new() { Font = PrintFont.Din, Size = 32, RightSize = 92, Bold = true, Spacing = 1.05f, Before = 8, After = 2 }));
        lines.Add(Rule(new() { Thickness = 8, After = 12 }));
        lines.AddRange(c.Vat.Select(r => Row(r, small)));
        lines.AddRange(c.VatNotes.Select(t => Text(t, small)));
        lines.AddRange(c.Payments.Select((r, i) => Row(r, i == 0 && c.Vat.Count > 0 ? value with { Before = 14 } : value)));

        if (c.Thanks != null) lines.Add(Side(c.Thanks, new() { Font = PrintFont.Din, Size = 36, Bold = true, Fit = true, Spacing = 1.2f, Before = 28, After = 4 }));
        lines.AddRange(c.Footer.Select(t => Side(t, small)));
        return lines;
    }

    /// <summary>A shop poster: two solid black blocks, the name and the total, each set as wide as the paper. No lines anywhere else.</summary>
    private static List<PrintLine> Bold(ReceiptContent c)
    {
        var body = new PrintLook { Size = 24, RightBold = true };
        var block = new PrintLook { Font = PrintFont.Heavy, Inverse = true, Fit = true, Spacing = 1.05f };
        var lines = new List<PrintLine>
        {
            Centered(c.StoreName ?? "Receipt", block with { Size = 104, PadTop = 20, PadBottom = 26, After = 14 }),
        };
        lines.AddRange(StoreLines(c).Select(t => Centered(t, new() { Size = 24, Bold = true })));

        lines.AddRange(c.Meta.Select((r, i) => Row(r, i == 0 ? body with { Before = 24 } : body)));

        for (var i = 0; i < c.Items.Count; i++)
        {
            var item = c.Items[i];
            lines.Add(Row(item.Name, item.Total, new() { Size = 32, Font = PrintFont.Heavy, Spacing = 1.15f, Before = i == 0 ? 28 : 14 }));
            lines.Add(Text($"{item.Quantity} x {item.UnitPrice}", new() { Size = 24 }));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, body));
        }

        lines.AddRange(c.Sums.Select((r, i) => Row(r, i == 0 ? body with { Before = 26 } : body)));
        lines.Add(Centered("Total", new() { Size = 30, Bold = true, Inverse = true, PadTop = 14, Before = 16 }));
        lines.Add(Centered(c.Total, block with { Size = 128, PadBottom = 24, After = 16 }));
        lines.AddRange(c.Vat.Select(r => Row(r, body)));
        lines.AddRange(c.VatNotes.Select(t => Text(t, new() { Size = 22 })));
        lines.AddRange(c.Payments.Select((r, i) => Row(r, i == 0 && c.Vat.Count > 0 ? body with { Before = 14 } : body)));

        if (c.Thanks != null) lines.Add(Centered(c.Thanks, new() { Size = 40, Font = PrintFont.Heavy, Fit = true, Spacing = 1.15f, Before = 30, After = 6 }));
        lines.AddRange(c.Footer.Select(t => Centered(t, new() { Size = 22 })));
        return lines;
    }

    /// <summary>A well-set menu: book letters, dotted leaders to the prices, and a thick-and-thin rule above and below the list.</summary>
    private static List<PrintLine> Elegant(ReceiptContent c)
    {
        var body = new PrintLook { Font = PrintFont.Serif, Size = 23, Spacing = 1.45f };
        var oxford = new PrintLook { Rule = PrintRule.Oxford, Thickness = 6, Before = 22, After = 18 };
        var lines = new List<PrintLine>
        {
            Centered(c.StoreName ?? "Receipt", new() { Font = PrintFont.Serif, Size = 68, Fit = true, Spacing = 1.1f, Before = 8, After = 12 }),
        };
        lines.AddRange(StoreLines(c).Select(t => Centered(t, body)));

        lines.Add(Rule(oxford));
        foreach (var item in c.Items)
        {
            lines.Add(Row(item.Name, item.Total, body with { Size = 28, Leader = true, Spacing = 1.25f, Before = 8 }));
            lines.Add(Text($"{item.Quantity} x {item.UnitPrice}", body));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, body));
        }
        lines.Add(Rule(oxford));

        lines.AddRange(c.Sums.Select(r => Row(r, body)));
        lines.Add(Row("Total", c.Total, new() { Font = PrintFont.Serif, Size = 40, RightSize = 60, Spacing = 1.2f, Before = 4, After = 14 }));
        lines.AddRange(c.Vat.Select(r => Row(r, body)));
        lines.AddRange(c.VatNotes.Select(t => Text(t, body)));
        lines.AddRange(c.Payments.Select((r, i) => Row(r, i == 0 && c.Vat.Count > 0 ? body with { Before = 14 } : body)));

        if (c.Thanks != null) lines.Add(Centered(c.Thanks, new() { Font = PrintFont.Serif, Italic = true, Size = 38, Fit = true, Spacing = 1.25f, Before = 34, After = 10 }));
        lines.AddRange(c.Footer.Select(t => Centered(t, body)));
        // The number and date are for the shop's records, so they close the slip as a colophon closes a book.
        lines.AddRange(c.Meta.Select((r, i) => Row(r, i == 0 ? body with { Before = 26 } : body)));
        return lines;
    }

    /// <summary>A ticket: narrow DIN letters, one line for each item and no line wasted. The shortest slip.</summary>
    private static List<PrintLine> Compact(ReceiptContent c)
    {
        var body = new PrintLook { Font = PrintFont.DinNarrow, Size = 24, Spacing = 1.12f };
        var rule = new PrintLook { Rule = PrintRule.Dashed, Before = 5, After = 4 };
        var lines = new List<PrintLine>
        {
            Row(c.StoreName ?? "Receipt", c.Number, body with { Size = 38, RightSize = 24, Bold = true, RightBold = false, Spacing = 1.05f }),
        };
        lines.AddRange(InPairs([.. StoreLines(c), .. c.Order is null ? [] : new[] { Said(c.Order) }, c.Date, .. c.People.Select(Said)], body));
        lines.Add(Rule(rule));

        var (quantity, price, total, stacked) = NumberColumns(c, 0.0185f);
        foreach (var item in c.Items)
        {
            if (stacked) lines.Add(Text(item.Name, body));
            lines.Add(Cells(
            [
                new(item.Quantity, quantity), new(stacked ? "" : item.Name, 1f - quantity - price - total),
                new(item.UnitPrice, price, PrintAlign.Right), new(item.Total, total, PrintAlign.Right, Bold: true),
            ], body));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, body));
        }

        lines.Add(Rule(rule));
        // A subtotal equal to the total says nothing new on a short slip.
        if (c.Sums.Count > 1 || c.Sums.Any(s => s.Value != c.Total)) lines.AddRange(InPairs([.. c.Sums.Select(Said)], body));
        lines.Add(Row("Total", c.Total, body with { Size = 48, Bold = true, Spacing = 1.02f }));
        lines.AddRange(InPairs([.. c.Payments.Select(Said)], body));
        lines.AddRange(InPairs([.. c.Vat.Select(Said), .. c.VatNotes], body));

        var first = true;
        foreach (var text in new[] { c.Thanks }.Concat(c.Footer).OfType<string>())
        {
            lines.Add(Centered(text, body with { Bold = first && c.Thanks != null, Before = first ? 10 : 0 }));
            first = false;
        }
        return lines;

        static string Said(ReceiptRow row) => $"{row.Label}: {row.Value}";

        // Two facts share a line, one at each edge, when both are short enough to stand side by side.
        static IEnumerable<PrintLine> InPairs(List<string> facts, PrintLook look)
        {
            const int roomForBoth = 48;
            for (var i = 0; i < facts.Count; i++)
            {
                var pair = i + 1 < facts.Count && facts[i].Length + facts[i + 1].Length <= roomForBoth;
                yield return pair ? Row(facts[i], facts[i + 1], look) : Text(facts[i], look);
                if (pair) i++;
            }
        }
    }

    /// <summary>An account book: figures in columns under their names, hairlines between the rows, one heavy line where the sum is drawn.</summary>
    private static List<PrintLine> Table(ReceiptContent c)
    {
        PrintLine Side(string text, PrintLook look) => OnNameSide(c, text, look);
        var body = new PrintLook { Size = 23 };
        var cell = new PrintLook { Size = 23, Spacing = 1.3f };
        var hairline = new PrintLook { Before = 5, After = 4 };
        var heavy = new PrintLook { Thickness = 5, Before = 6, After = 8 };
        var lines = new List<PrintLine> { Side(c.StoreName ?? "Receipt", new() { Size = 54, Bold = true, Fit = true, Spacing = 1.12f, After = 4 }) };
        lines.AddRange(StoreLines(c).Select(t => Side(t, body)));

        lines.AddRange(c.Meta.Select((r, i) => Row(r, (i == 0 ? cell with { Before = 20 } : cell) with { RightBold = true })));

        var (quantity, price, total, stacked) = NumberColumns(c, 0.0225f);
        var name = 1f - quantity - price - total;
        // An Arabic name starts at the right of its column, so its heading stands there too.
        var arabic = c.Items.Count > 0 && c.Items.All(i => TextRuns.ReadsRightToLeft(i.Name));
        lines.Add(Cells(
        [
            new("Item", name, arabic ? PrintAlign.Right : PrintAlign.Left), new("Qty", quantity, PrintAlign.Right), new("Price", price, PrintAlign.Right), new("Total", total, PrintAlign.Right),
        ], cell with { Before = 22 }));
        lines.Add(Rule(heavy));
        for (var i = 0; i < c.Items.Count; i++)
        {
            var item = c.Items[i];
            if (i > 0) lines.Add(Rule(hairline));
            if (stacked) lines.Add(Text(item.Name, cell with { Bold = true }));
            lines.Add(Cells(
            [
                new(stacked ? "" : item.Name, name, Bold: true), new(item.Quantity, quantity, PrintAlign.Right), new(item.UnitPrice, price, PrintAlign.Right),
                new(item.Total, total, PrintAlign.Right, Bold: true),
            ], cell));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, cell));
        }
        lines.Add(Rule(heavy));

        lines.AddRange(c.Sums.Select(r => Row(r, cell)));
        lines.Add(Row("Total", c.Total, new() { Size = 50, Bold = true, Spacing = 1.15f, Before = 4 }));
        lines.Add(Rule(heavy));
        lines.AddRange(c.Vat.Select(r => Row(r, cell)));
        lines.AddRange(c.Payments.Select((r, i) => Row(r, i == 0 && c.Vat.Count > 0 ? cell with { Before = 14 } : cell)));

        lines.AddRange(c.VatNotes.Select((t, i) => Text(t, body with { Before = i == 0 ? 14 : 0 })));
        if (c.Thanks != null) lines.Add(Side(c.Thanks, body with { Size = 32, Bold = true, Fit = true, Before = 22, After = 2 }));
        lines.AddRange(c.Footer.Select(t => Side(t, body)));
        return lines;
    }

    /// <summary>
    /// The shares of the line that quantity, unit price and total need for their widest value; the name gets the rest.
    /// Amounts in Lebanese pounds can leave it too little: then <c>Stacked</c> asks for the name on a line of its own above its figures.
    /// <paramref name="digit"/> is what one letter takes in the style's face.
    /// </summary>
    private static (float Quantity, float Price, float Total, bool Stacked) NumberColumns(ReceiptContent c, float digit)
    {
        float Share(Func<ReceiptLine, string> column, float min, float max) =>
            Math.Clamp(c.Items.Select(i => column(i).Length).DefaultIfEmpty(0).Max() * digit + 0.035f, min, max);
        var (quantity, price, total) = (Share(i => i.Quantity, 0.07f, 0.16f), Share(i => i.UnitPrice, 0.13f, 0.34f), Share(i => i.Total, 0.13f, 0.34f));
        return (quantity, price, total, Stacked: quantity + price + total > 0.6f);
    }

    /// <summary>Address, phone and tax number as finished lines. The store name is every style's own heading.</summary>
    private static IEnumerable<string> StoreLines(ReceiptContent c)
    {
        foreach (var line in c.Address) yield return line;
        if (c.Phone != null) yield return $"Phone: {c.Phone}";
        if (c.TaxNumber != null) yield return $"{c.TaxNumber.Label}: {c.TaxNumber.Value}";
    }

    /// <summary>
    /// For the heading and footer of a style that is not centred: all of it keeps to the side the store name starts from, so an Arabic name
    /// does not sit across from its phone number.
    /// </summary>
    private static PrintLine OnNameSide(ReceiptContent c, string text, PrintLook look)
        => Text(text, look) with { Align = TextRuns.ReadsRightToLeft(c.StoreName ?? "") ? PrintAlign.Right : PrintAlign.Left };

    private static PrintLine Text(string text, PrintLook look) => PrintLine.Plain(text) with { Look = look };
    private static PrintLine Centered(string text, PrintLook look) => PrintLine.Centered(text) with { Look = look };
    private static PrintLine Row(string label, string value, PrintLook look) => PrintLine.Row(label, value) with { Look = look };
    private static PrintLine Row(ReceiptRow row, PrintLook look) => Row(row.Label, row.Value, look);
    private static PrintLine Rule(PrintLook look) => PrintLine.Separator() with { Look = look };
    private static PrintLine Cells(IReadOnlyList<PrintCell> cells, PrintLook look) => PrintLine.Plain("") with { Cells = cells, Look = look };
}
