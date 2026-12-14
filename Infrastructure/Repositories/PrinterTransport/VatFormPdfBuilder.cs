using Core.IRepositories.PrinterTransport;
using Core.Printing;
using SkiaSharp;

namespace Infrastructure.Repositories.PrinterTransport;

/// <summary>
/// The VAT declaration worksheet on one A4 page: the shop and the period at the top, the boxes in a table with the form's three columns,
/// then the tax calculation and the notes. Every line carries its Arabic under it, as on the Ministry's form.
/// </summary>
public sealed class VatFormPdfBuilder : IVatFormPdfBuilder
{
    private const float PageWidth = 595.28f, PageHeight = 841.89f;
    private const float Left = 44f, Right = PageWidth - 44f, Top = 44f;
    private const float BoxTo = 84f, LineTo = 290f, Col1To = 380f, Col2To = 466f;

    private static readonly SKTypeface Regular = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
    private static readonly SKTypeface Semibold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

    public byte[] Build(VatFormSheet form)
    {
        using var stream = new SKDynamicMemoryWStream();
        using (var pdf = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = $"VAT form {form.PeriodFrom} to {form.PeriodTo}", Author = form.StoreName }))
        using (var text = new TextPainter())
        using (var ink = new SKPaint { Color = new SKColor(0x1A, 0x1A, 0x1A), IsAntialias = true })
        using (var quiet = new SKPaint { Color = new SKColor(0x5F, 0x5F, 0x5F), IsAntialias = true })
        using (var hair = new SKPaint { Color = new SKColor(0xCF, 0xCF, 0xCF), StrokeWidth = 0.6f, IsAntialias = true })
        using (var rule = new SKPaint { Color = new SKColor(0x1A, 0x1A, 0x1A), StrokeWidth = 1.2f, IsAntialias = true })
        using (var shade = new SKPaint { Color = new SKColor(0xF2, 0xF2, 0xF2), IsAntialias = true })
        {
            var canvas = pdf.BeginPage(PageWidth, PageHeight);
            canvas.Clear(SKColors.White);
            var y = Top;

            Ink Font(bool bold, float size) => new(bold ? Semibold : Regular, size);
            // An amount wider than its column (fit) is set smaller rather than run into the next one.
            void Draw(string? s, float x, float baseline, SKTextAlign align, Ink font, SKPaint paint, float fit = 0)
            {
                if (string.IsNullOrEmpty(s)) return;
                var width = text.Measure(s, font);
                text.Draw(canvas, s, x, baseline, align, fit > 0 && width > fit ? font with { Size = font.Size * fit / width } : font, paint);
            }

            // Heading: what this is, in both languages, and that it is the shop's worksheet, not the Ministry's form.
            Draw("VAT declaration worksheet (form Q1-2)", Left, y + 16f, SKTextAlign.Left, Font(true, 15f), ink);
            Draw("التصريح الدوري عن الضريبة على القيمة المضافة", Right, y + 38f, SKTextAlign.Right, Font(true, 13f), ink);
            y += 52f;
            Draw("Figures to copy onto the Ministry of Finance form, in whole Lebanese pounds.", Left, y + 9f, SKTextAlign.Left, Font(false, 8.5f), quiet);
            Draw("أرقام لنقلها إلى نموذج وزارة المالية، بالليرة اللبنانية.", Right, y + 9f, SKTextAlign.Right, Font(false, 8.5f), quiet);
            y += 22f;

            foreach (var (label, arabic, value) in new[]
            {
                ("Taxpayer", "المكلف", form.StoreName),
                ("VAT number", "الرقم الضريبي", form.VatNumber ?? "—"),
                ("Period", "الفترة", $"{form.PeriodFrom} to {form.PeriodTo}"),
            })
            {
                Draw($"{label} · {arabic}", Left, y + 10f, SKTextAlign.Left, Font(false, 9f), quiet);
                Draw(value, Left + 150f, y + 10f, SKTextAlign.Left, Font(true, 10f), ink);
                y += 16f;
            }
            y += 12f;

            // The boxes: number, line, and the three columns.
            var head = Font(true, 8.5f);
            var headAr = Font(false, 8f);
            (string En, string Ar, float X, SKTextAlign Align)[] columns =
            [
                ("Box", "الخانة", Left, SKTextAlign.Left),
                ("Line", "البيان", BoxTo, SKTextAlign.Left),
                ("(1) Before VAT", "دون الضريبة", Col1To, SKTextAlign.Right),
                ("(2) VAT due", "الضريبة المستحقة", Col2To, SKTextAlign.Right),
                ("(3) Deductible", "القابلة للحسم", Right, SKTextAlign.Right),
            ];
            foreach (var c in columns)
            {
                Draw(c.En, c.X, y + 9f, c.Align, head, ink);
                Draw(c.Ar, c.X, y + 21f, c.Align, headAr, quiet);
            }
            y += 28f;
            canvas.DrawLine(Left, y, Right, y, rule);

            foreach (var line in form.Lines)
            {
                const float height = 30f;
                if (line.Total) canvas.DrawRect(Left, y, Right - Left, height, shade);
                var font = Font(line.Total, 9.5f);
                Draw(line.Box, Left + 4f, y + 13f, SKTextAlign.Left, Font(true, 9.5f), ink);
                Draw(line.Label, BoxTo, y + 13f, SKTextAlign.Left, font, ink);
                Draw(line.Arabic, BoxTo, y + 25f, SKTextAlign.Left, Font(false, 8f), quiet);
                Draw(line.Amount, Col1To, y + 13f, SKTextAlign.Right, font, ink, Col1To - LineTo - 6f);
                Draw(line.VatDue, Col2To, y + 13f, SKTextAlign.Right, font, ink, Col2To - Col1To - 6f);
                Draw(line.VatDeductible, Right, y + 13f, SKTextAlign.Right, font, ink, Right - Col2To - 6f);
                y += height;
                canvas.DrawLine(Left, y, Right, y, hair);
            }
            y += 22f;

            Draw("Tax calculation · احتساب الضريبة", Left, y + 10f, SKTextAlign.Left, Font(true, 10.5f), ink);
            y += 18f;
            canvas.DrawLine(Left, y, Right, y, rule);
            foreach (var line in form.Result)
            {
                const float height = 30f;
                if (line.Total) canvas.DrawRect(Left, y, Right - Left, height, shade);
                var font = Font(line.Total, 9.5f);
                Draw(line.Box, Left + 4f, y + 13f, SKTextAlign.Left, Font(true, 9.5f), ink);
                Draw(line.Label, BoxTo, y + 13f, SKTextAlign.Left, font, ink);
                Draw(line.Arabic, BoxTo, y + 25f, SKTextAlign.Left, Font(false, 8f), quiet);
                Draw(line.Value, Right, y + 13f, SKTextAlign.Right, font, ink, 140f);
                y += height;
                canvas.DrawLine(Left, y, Right, y, hair);
            }
            y += 20f;

            foreach (var note in form.Notes)
            {
                Draw(note, Left, y + 9f, SKTextAlign.Left, Font(false, 8.5f), quiet);
                y += 13f;
            }

            Draw($"Printed {DateTime.Now:yyyy-MM-dd HH:mm}", Left, PageHeight - 30f, SKTextAlign.Left, Font(false, 8f), quiet);
            Draw("Signature and stamp · التوقيع والختم: ____________________", Right, PageHeight - 30f, SKTextAlign.Right, Font(false, 8.5f), quiet);
            pdf.EndPage();
            pdf.Close();
        }
        using var data = stream.DetachAsData();
        return data.ToArray();
    }
}
