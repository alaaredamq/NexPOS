using Core.Printing;

namespace Infrastructure.Repositories.PrinterTransport;

/// <summary>
/// The receipt styles (<see cref="ReceiptStyles"/>): each turns the same <see cref="ReceiptContent"/> into printable lines. Sizes are in
/// printer dots, 8 per mm; nothing goes under 20 (2.5 mm), which is as small as a thermal head prints cleanly. Black and white only.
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

    private static List<PrintLine> Modern(ReceiptContent c)
    {
        var small = new PrintLook { Size = 22 };
        var value = small with { RightBold = true };
        // The whole heading and footer keep to the side the store name starts from, so an Arabic name does not sit across from its phone number.
        var side = TextRuns.ReadsRightToLeft(c.StoreName ?? "") ? PrintAlign.Right : PrintAlign.Left;
        PrintLine Side(string text, PrintLook look) => Text(text, look) with { Align = side };
        var lines = new List<PrintLine> { Side(c.StoreName ?? "Receipt", new() { Size = 50, Bold = true, Spacing = 1.15f, After = 4 }) };
        lines.AddRange(StoreLines(c).Select(t => Side(t, small)));

        lines.Add(Rule(new() { Thickness = 6, Before = 14, After = 12 }));
        lines.AddRange(c.Meta.Select(r => Row(r, value)));
        lines.Add(Rule(new() { Before = 12, After = 8 }));

        foreach (var item in c.Items)
        {
            lines.Add(Row(item.Name, item.Total, new() { Size = 27, Bold = true, Before = 8 }));
            lines.Add(Text($"{item.Quantity} x {item.UnitPrice}", small));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, small));
        }

        lines.Add(Rule(new() { Before = 14, After = 8 }));
        lines.AddRange(c.Sums.Select(r => Row(r, small)));
        lines.Add(Row("Total", c.Total, new() { Size = 32, RightSize = 54, Bold = true, Spacing = 1.2f, Before = 4 }));
        lines.AddRange(c.Vat.Select(r => Row(r, small)));
        lines.AddRange(c.VatNotes.Select(t => Text(t, small)));

        if (c.Payments.Count > 0)
        {
            lines.Add(Rule(new() { Before = 12, After = 8 }));
            lines.AddRange(c.Payments.Select(r => Row(r, value)));
        }
        lines.Add(Rule(new() { Thickness = 6, Before = 14, After = 12 }));
        if (c.Thanks != null) lines.Add(Side(c.Thanks, new() { Size = 28, Bold = true }));
        lines.AddRange(c.Footer.Select(t => Side(t, small)));
        return lines;
    }

    private static List<PrintLine> Bold(ReceiptContent c)
    {
        var body = new PrintLook { Size = 24, RightBold = true };
        var thick = new PrintLook { Thickness = 8, Before = 12, After = 10 };
        var lines = new List<PrintLine>
        {
            Centered(c.StoreName ?? "Receipt", new() { Size = 50, Font = PrintFont.Heavy, Inverse = true, Pad = 16, Spacing = 1.2f, After = 10 }),
        };
        lines.AddRange(StoreLines(c).Select(t => Centered(t, new() { Size = 24, Bold = true })));

        lines.Add(Rule(thick));
        lines.AddRange(c.Meta.Select(r => Row(r, body)));
        lines.Add(Rule(thick));

        foreach (var item in c.Items)
        {
            lines.Add(Row(item.Name, item.Total, new() { Size = 29, Bold = true, Before = 6 }));
            lines.Add(Text($"{item.Quantity} x {item.UnitPrice}", new() { Size = 24 }));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, body));
        }

        lines.Add(Rule(thick));
        lines.AddRange(c.Sums.Select(r => Row(r, body)));
        lines.Add(Row("TOTAL", c.Total, new() { Size = 46, Font = PrintFont.Heavy, Inverse = true, Pad = 12, Spacing = 1.15f, Before = 10, After = 10 }));
        lines.AddRange(c.Vat.Select(r => Row(r, body)));
        lines.AddRange(c.VatNotes.Select(t => Centered(t, new() { Size = 22 })));
        lines.AddRange(c.Payments.Select((r, i) => Row(r, i == 0 && c.Vat.Count > 0 ? body with { Before = 10 } : body)));

        if (c.Thanks != null) lines.Add(Centered(c.Thanks, new() { Size = 32, Font = PrintFont.Heavy, Before = 22 }));
        lines.AddRange(c.Footer.Select(t => Centered(t, new() { Size = 22 })));
        return lines;
    }

    private static List<PrintLine> Elegant(ReceiptContent c)
    {
        var body = new PrintLook { Font = PrintFont.Serif, Size = 23 };
        var aside = body with { Size = 21, Italic = true };
        var ornament = new PrintLook { Rule = PrintRule.Ornament, Before = 14, After = 12 };
        var doubled = new PrintLook { Rule = PrintRule.Double, Before = 8, After = 6 };
        var lines = new List<PrintLine>
        {
            Centered(c.StoreName ?? "Receipt", new() { Font = PrintFont.Serif, Size = 50, Tracking = 2, Spacing = 1.2f, After = 6 }),
        };
        lines.AddRange(StoreLines(c).Select(t => Centered(t, aside)));

        lines.Add(Rule(ornament));
        lines.AddRange(c.Meta.Select(r => Row(r, body)));
        lines.Add(Rule(ornament));

        foreach (var item in c.Items)
        {
            lines.Add(Row(item.Name, item.Total, body with { Size = 26, Leader = true, Before = 6 }));
            lines.Add(Text($"{item.Quantity} x {item.UnitPrice}", aside));
            if (item.Discount != null) lines.Add(Row("Discount", item.Discount, aside));
        }

        lines.Add(Rule(ornament));
        lines.AddRange(c.Sums.Select(r => Row(r, body)));
        lines.Add(Rule(doubled));
        lines.Add(Row("Total", c.Total, new() { Font = PrintFont.Serif, Size = 42, Bold = true, Spacing = 1.2f }));
        lines.Add(Rule(doubled));
        lines.AddRange(c.Vat.Select(r => Row(r, body)));
        lines.AddRange(c.VatNotes.Select(t => Centered(t, aside)));
        lines.AddRange(c.Payments.Select((r, i) => Row(r, i == 0 && c.Vat.Count > 0 ? body with { Before = 10 } : body)));

        if (c.Thanks != null) lines.Add(Centered(c.Thanks, new() { Font = PrintFont.Serif, Italic = true, Size = 31, Before = 24, After = 6 }));
        lines.AddRange(c.Footer.Select(t => Centered(t, body with { Size = 21 })));
        return lines;
    }

    private static List<PrintLine> Compact(ReceiptContent c)
    {
        const string dot = " · ";
        var body = new PrintLook { Size = 21, Spacing = 1.2f };
        var small = body with { Size = 20 };
        var rule = new PrintLook { Rule = PrintRule.Dashed, Before = 5, After = 4 };
        var lines = new List<PrintLine> { Centered(c.StoreName ?? "Receipt", new() { Size = 32, Bold = true, Spacing = 1.15f }) };
        var store = string.Join(dot, StoreLines(c));
        if (store.Length > 0) lines.Add(Centered(store, small));

        lines.Add(Rule(rule));
        lines.Add(Row(c.Number, c.Date, small));
        if (c.People.Count > 0) lines.Add(Text(string.Join(dot, c.People.Select(p => $"{p.Label}: {p.Value}")), small));
        lines.Add(Rule(rule));

        foreach (var item in c.Items)
        {
            // One piece: the price is the total on the right. Anything else needs its sum spelled out, on a line of its own so that an
            // Arabic name and the numbers keep their own directions.
            lines.Add(Row(item.Name, item.Total, body with { RightBold = true }));
            if (!item.SinglePiece || item.Discount != null)
                lines.Add(Text($"   {item.Quantity} x {item.UnitPrice}{(item.Discount is null ? "" : $"   Discount {item.Discount}")}", small));
        }

        lines.Add(Rule(rule));
        // A subtotal equal to the total says nothing new on a short slip.
        if (c.Sums.Count > 1 || c.Sums.Any(s => s.Value != c.Total)) lines.AddRange(c.Sums.Select(r => Row(r, body)));
        lines.Add(Row("TOTAL", c.Total, new() { Size = 34, Bold = true, Spacing = 1.15f }));
        if (c.Vat.Count > 0) lines.Add(Text(string.Join(dot, c.Vat.Select(r => $"{r.Label}: {r.Value}").Concat(c.VatNotes)), small));
        if (c.Payments.Count > 0) lines.Add(Text(string.Join(dot, c.Payments.Select(r => $"{r.Label}: {r.Value}")), small));

        lines.Add(Rule(rule));
        if (c.Thanks != null) lines.Add(Centered(c.Thanks, body with { Bold = true }));
        if (c.Footer.Count > 0) lines.Add(Centered(string.Join(dot, c.Footer), small));
        return lines;
    }

    private static List<PrintLine> Table(ReceiptContent c)
    {
        var body = new PrintLook { Size = 23 };
        var lines = new List<PrintLine> { Centered(c.StoreName ?? "Receipt", new() { Size = 42, Bold = true, Spacing = 1.2f }) };
        lines.AddRange(StoreLines(c).Select(t => Centered(t, body with { Size = 22 })));

        var grid = new PrintLook { Size = 22, Grid = true, Pad = 5, Spacing = 1.25f };
        var first = true;
        foreach (var row in c.Meta)
        {
            lines.Add(Cells([new(row.Label, 0.3f, Bold: true), new(row.Value, 0.7f)], first ? grid with { Before = 14 } : grid));
            first = false;
        }

        // The number columns take the room their widest value needs, the name gets the rest.
        float Share(Func<ReceiptLine, string> column, float min, float max) =>
            Math.Clamp(c.Items.Select(i => column(i).Length).DefaultIfEmpty(0).Max() * 0.0225f + 0.035f, min, max);
        var quantity = Share(i => i.Quantity, 0.11f, 0.16f);
        var price = Share(i => i.UnitPrice, 0.16f, 0.26f);
        var total = Share(i => i.Total, 0.16f, 0.26f);
        var name = 1f - quantity - price - total;

        lines.Add(Cells(
        [
            new("Item", name), new("Qty", quantity, PrintAlign.Center), new("Price", price, PrintAlign.Right), new("Total", total, PrintAlign.Right),
        ], grid with { Inverse = true, Bold = true, Before = 14 }));
        foreach (var item in c.Items)
        {
            lines.Add(Cells(
            [
                new(item.Name, name), new(item.Quantity, quantity, PrintAlign.Center), new(item.UnitPrice, price, PrintAlign.Right),
                new(item.Total, total, PrintAlign.Right, Bold: true),
            ], grid));
            if (item.Discount != null)
                lines.Add(Cells([new("Discount", 1f - total, PrintAlign.Right), new(item.Discount, total, PrintAlign.Right)], grid));
        }

        // Wide enough for "-$1234.56" and a long Lebanese pound total alike.
        const float value = 0.42f;
        first = true;
        foreach (var sum in c.Sums)
        {
            lines.Add(Cells([new(sum.Label, 1f - value), new(sum.Value, value, PrintAlign.Right)], first ? grid with { Before = 14 } : grid));
            first = false;
        }
        lines.Add(Cells([new("TOTAL", 1f - value), new(c.Total, value, PrintAlign.Right)], grid with { Size = 34, Bold = true, Inverse = true, Pad = 8 }));
        lines.AddRange(c.Vat.Select(r => Cells([new(r.Label, 1f - value), new(r.Value, value, PrintAlign.Right)], grid)));
        lines.AddRange(c.Payments.Select((r, i) => Cells([new(r.Label, 1f - value), new(r.Value, value, PrintAlign.Right)], i == 0 ? grid with { Before = 14 } : grid)));

        lines.AddRange(c.VatNotes.Select((t, i) => Centered(t, body with { Size = 21, Before = i == 0 ? 10 : 0 })));
        if (c.Thanks != null) lines.Add(Centered(c.Thanks, body with { Size = 26, Bold = true, Before = 16 }));
        lines.AddRange(c.Footer.Select(t => Centered(t, body with { Size = 21 })));
        return lines;
    }

    /// <summary>Address, phone and tax number as finished lines. The store name is every style's own heading.</summary>
    private static IEnumerable<string> StoreLines(ReceiptContent c)
    {
        foreach (var line in c.Address) yield return line;
        if (c.Phone != null) yield return $"Phone: {c.Phone}";
        if (c.TaxNumber != null) yield return $"{c.TaxNumber.Label}: {c.TaxNumber.Value}";
    }

    private static PrintLine Text(string text, PrintLook look) => PrintLine.Plain(text) with { Look = look };
    private static PrintLine Centered(string text, PrintLook look) => PrintLine.Centered(text) with { Look = look };
    private static PrintLine Row(string label, string value, PrintLook look) => PrintLine.Row(label, value) with { Look = look };
    private static PrintLine Row(ReceiptRow row, PrintLook look) => Row(row.Label, row.Value, look);
    private static PrintLine Rule(PrintLook look) => PrintLine.Separator() with { Look = look };
    private static PrintLine Cells(IReadOnlyList<PrintCell> cells, PrintLook look) => PrintLine.Plain("") with { Cells = cells, Look = look };
}
