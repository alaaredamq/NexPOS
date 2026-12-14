using Core.IRepositories.PrinterTransport;
using Core.Printing;
using SkiaSharp;

namespace Infrastructure.Repositories.PrinterTransport;

/// <summary>
/// The invoice on an A4 sheet: shop and customer at the top, the lines in a table, the sums under its amount column. Unlike the other
/// documents it is laid out for the full page, not as a receipt-width strip. Every label carries its Arabic under it.
/// </summary>
public sealed class InvoicePdfBuilder : IInvoicePdfBuilder
{
    private const float PageWidth = 595.28f, PageHeight = 841.89f;
    private const float Left = 48f, Right = PageWidth - 48f, Top = 48f;
    /// <summary>Nothing but the page footer goes below this.</summary>
    private const float Bottom = PageHeight - 64f;

    private const float Body = 9.5f, Small = 8.5f, Lead = 13.5f;
    private const float CellPad = 5f, Gap = 12f;
    private const float SumsLeft = 330f;

    public byte[] Build(InvoiceSheet invoice)
    {
        // Two passes: "Page 1 of 3" can only be written once the pages are counted.
        using (var counting = new Sheet(invoice, pages: 0))
        {
            Draw(counting, out _);
            using var sheet = new Sheet(invoice, counting.Page);
            Draw(sheet, out var pdf);
            return pdf;
        }
    }

    private static void Draw(Sheet sheet, out byte[] pdf)
    {
        sheet.Heading();
        sheet.Lines();
        sheet.Sums();
        pdf = sheet.Close();
    }

    /// <summary>One column of the lines table; numbers are set against its right edge.</summary>
    private readonly record struct Column(string Heading, string Arabic, float From, float To, bool Number);

    private sealed class Sheet : IDisposable
    {
        private static readonly SKTypeface Regular = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
        private static readonly SKTypeface Semibold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

        private readonly InvoiceSheet _invoice;
        private readonly int _pages;
        private readonly SKDynamicMemoryWStream _stream = new();
        private readonly SKDocument _pdf;
        private readonly TextPainter _text = new();
        private readonly SKPaint _ink = new() { Color = new SKColor(0x1A, 0x1A, 0x1A), IsAntialias = true };
        private readonly SKPaint _quiet = new() { Color = new SKColor(0x5F, 0x5F, 0x5F), IsAntialias = true };
        private readonly SKPaint _hair = new() { Color = new SKColor(0xCF, 0xCF, 0xCF), StrokeWidth = 0.6f, IsAntialias = true };
        private readonly SKPaint _rule = new() { Color = new SKColor(0x1A, 0x1A, 0x1A), StrokeWidth = 1.2f, IsAntialias = true };
        private readonly Column[] _columns;

        private SKCanvas _canvas = null!;
        private float _y;

        public int Page { get; private set; }

        public Sheet(InvoiceSheet invoice, int pages)
        {
            _invoice = invoice;
            _pages = pages;
            _pdf = SKDocument.CreatePdf(_stream, new SKDocumentPdfMetadata { Title = $"{invoice.Title} {invoice.Number}", Author = invoice.StoreName });
            _columns = invoice.HasVat
                ? [new("Item", "الصنف", Left, 278, false), new("Quantity", "الكمية", 278, 342, true), new("Unit price", "سعر الوحدة", 342, 424, true),
                    new("VAT", "الضريبة", 424, 468, true), new("Amount", "المبلغ", 468, Right, true)]
                : [new("Item", "الصنف", Left, 310, false), new("Quantity", "الكمية", 310, 378, true), new("Unit price", "سعر الوحدة", 378, 462, true),
                    new("Amount", "المبلغ", 462, Right, true)];
            NewPage();
        }

        public void Dispose()
        {
            _pdf.Dispose();
            _stream.Dispose();
            _text.Dispose();
            _ink.Dispose();
            _quiet.Dispose();
            _hair.Dispose();
            _rule.Dispose();
        }

        public byte[] Close()
        {
            Footer();
            _pdf.EndPage();
            _pdf.Close();
            using var data = _stream.DetachAsData();
            return data.ToArray();
        }

        public void Heading()
        {
            // The title keeps its corner; a long shop name wraps beside it.
            var title = new Ink(Semibold, 17f);
            var titleWidth = Math.Max(_text.Measure(_invoice.Title, title), _text.Measure(_invoice.TitleArabic, title with { Size = 14f }));
            var titleTop = _y;
            _text.Draw(_canvas, _invoice.Title, Right, _y + 17f, SKTextAlign.Right, title, _ink);
            _text.Draw(_canvas, _invoice.TitleArabic, Right, _y + 37f, SKTextAlign.Right, title with { Size = 14f }, _ink);

            foreach (var row in Wrap(_invoice.StoreName, new Ink(Semibold, 17f), Right - Left - titleWidth - 24f))
            {
                _text.Draw(_canvas, row, Left, _y + 17f, SKTextAlign.Left, title, _ink);
                _y += 22f;
            }
            _y = Math.Max(_y, titleTop + 44f) + 4f;

            var top = _y;
            Paragraphs(_invoice.StoreLines, Left, SumsLeft - Gap, new Ink(Regular, Body), _quiet);
            var storeBottom = _y;

            _y = top;
            InvoiceRow[] meta =
            [
                new("Number", _invoice.Number) { Arabic = "الرقم" },
                new("Receipt", _invoice.ReceiptNumber ?? "") { Arabic = "الإيصال" },
                new("Date", _invoice.Date) { Arabic = "التاريخ" },
                new("Currency", _invoice.Currency) { Arabic = "العملة" },
            ];
            foreach (var row in meta)
                if (row.Value.Length > 0) Pair(row, SumsLeft);

            _y = Math.Max(storeBottom, _y) + 14f;
            Line(_rule);
            _y += 14f;

            Text("Bill to · العميل", Left, new Ink(Regular, Small), _quiet);
            Paragraphs([_invoice.CustomerName], Left, Right, new Ink(Semibold, 11.5f), _ink, 15f);
            Paragraphs(_invoice.CustomerLines, Left, Right, new Ink(Regular, Body), _ink);
            _y += 16f;
        }

        public void Lines()
        {
            TableHead();
            var name = new Ink(Regular, Body);
            var code = new Ink(Regular, Small);
            foreach (var line in _invoice.Lines)
            {
                var item = _columns[0];
                var rows = Wrap(line.Name, name, item.To - item.From - Gap);
                var height = CellPad * 2 + rows.Count * Lead + (line.Code is null ? 0 : 11f) - 3f;
                if (_y + height > Bottom)
                {
                    NextPage();
                    TableHead();
                }

                var y = _y + CellPad + Body - 1f;
                string?[] cells = _invoice.HasVat
                    ? [line.Quantity, line.UnitPrice, line.Vat, line.Amount]
                    : [line.Quantity, line.UnitPrice, line.Amount];
                for (var i = 0; i < cells.Length; i++)
                {
                    var column = _columns[i + 1];
                    _text.Draw(_canvas, cells[i], column.To, y, SKTextAlign.Right, Fit(cells[i], name, column.To - column.From - 6f), _ink);
                }
                foreach (var row in rows)
                {
                    _text.Draw(_canvas, row, item.From, y, SKTextAlign.Left, name, _ink);
                    y += Lead;
                }
                if (line.Code is not null) _text.Draw(_canvas, line.Code, item.From, y - 2f, SKTextAlign.Left, code, _quiet);

                _y += height;
                Line(_hair);
            }
            _y += 12f;
        }

        public void Sums()
        {
            var ink = new Ink(Regular, Body);
            var notes = _invoice.Notes is null ? [] : Wrap(_invoice.Notes, ink, SumsLeft - Left - 24f);
            var rows = _invoice.Totals.Count + _invoice.Lbp.Count + _invoice.Settled.Count;
            // The sums and the signature stay on one page, with the notes beside them. A row with its Arabic under it takes 26pt.
            var height = Math.Max(rows * 26f + 50f, 60f + notes.Count * Lead) + 80f;
            if (_y + height > Bottom) NextPage();

            var top = _y;
            foreach (var row in _invoice.Totals)
            {
                if (row.Strong)
                {
                    _y += 3f;
                    Line(_rule, SumsLeft);
                    _y += 5f;
                }
                Pair(row, SumsLeft);
            }
            if (_invoice.Lbp.Count > 0)
            {
                _y += 6f;
                foreach (var row in _invoice.Lbp) Pair(row, SumsLeft);
            }
            _y += 6f;
            Line(_hair, SumsLeft);
            _y += 6f;
            foreach (var row in _invoice.Settled) Pair(row, SumsLeft);
            var sumsBottom = _y;

            _y = top;
            if (_invoice.HasVat)
            {
                Text("Prices include VAT.", Left, ink, _quiet);
                Text("الأسعار تشمل الضريبة على القيمة المضافة", Left, ink, _quiet);
            }
            if (notes.Count > 0)
            {
                if (_invoice.HasVat) _y += 6f;
                Text("Notes · ملاحظات", Left, new Ink(Regular, Small), _quiet);
                foreach (var row in notes)
                {
                    // Notes longer than the page are cut rather than run through the footer.
                    if (_y + Lead + 70f > Bottom) break;
                    Text(row, Left, ink, _ink);
                }
            }

            _y = Math.Max(sumsBottom, _y) + 46f;
            _canvas.DrawLine(Left, _y, Left + 190f, _y, _hair);
            _y += 4f;
            Text("Signature and stamp · التوقيع والختم", Left, new Ink(Regular, Small), _quiet);
        }

        private void TableHead()
        {
            var ink = new Ink(Semibold, Small);
            var arabic = new Ink(Regular, Small - 0.5f);
            foreach (var column in _columns)
            {
                var x = column.Number ? column.To : column.From;
                var align = column.Number ? SKTextAlign.Right : SKTextAlign.Left;
                _text.Draw(_canvas, column.Heading, x, _y + Small, align, ink, _ink);
                _text.Draw(_canvas, column.Arabic, x, _y + Small + 11f, align, arabic, _quiet);
            }
            _y += Small + 19f;
            Line(_rule);
        }

        /// <summary>A label at <paramref name="from"/> and its value against the right margin.</summary>
        private void Pair(InvoiceRow row, float from)
        {
            var ink = row.Strong ? new Ink(Semibold, 12f) : new Ink(Regular, Body);
            var baseline = _y + ink.Size;
            var label = _text.Measure(row.Label, ink);
            _text.Draw(_canvas, row.Label, from, baseline, SKTextAlign.Left, ink, row.Strong ? _ink : _quiet);
            _text.Draw(_canvas, row.Value, Right, baseline, SKTextAlign.Right, Fit(row.Value, ink, Right - from - label - Gap), _ink);
            if (row.Arabic is not null)
            {
                _text.Draw(_canvas, row.Arabic, from, baseline + 10.5f, SKTextAlign.Left, new Ink(Regular, Small - 1f), _quiet);
                _y += 10f;
            }
            _y += row.Strong ? 19f : 16f;
        }

        private void Paragraphs(IEnumerable<string> paragraphs, float from, float to, Ink ink, SKPaint paint, float lead = Lead)
        {
            foreach (var row in paragraphs.SelectMany(p => Wrap(p, ink, to - from)))
            {
                _text.Draw(_canvas, row, from, _y + ink.Size, SKTextAlign.Left, ink, paint);
                _y += lead;
            }
        }

        private void Text(string text, float x, Ink ink, SKPaint paint)
        {
            _text.Draw(_canvas, text, x, _y + ink.Size, SKTextAlign.Left, ink, paint);
            _y += Lead;
        }

        private void Line(SKPaint paint, float from = Left) => _canvas.DrawLine(from, _y, Right, _y, paint);

        private void NewPage()
        {
            _canvas = _pdf.BeginPage(PageWidth, PageHeight);
            _canvas.Clear(SKColors.White);
            _y = Top;
            Page++;
        }

        private void NextPage()
        {
            Footer();
            _pdf.EndPage();
            NewPage();
        }

        private void Footer()
        {
            var ink = new Ink(Regular, Small);
            var y = PageHeight - 36f;
            _text.Draw(_canvas, $"{_invoice.Title[..1]}{_invoice.Title[1..].ToLowerInvariant()} {_invoice.Number}", Left, y, SKTextAlign.Left, ink, _quiet);
            _text.Draw(_canvas, $"Page {Page} of {_pages}", Right, y, SKTextAlign.Right, ink, _quiet);
        }

        /// <summary>Smaller letters for an amount too wide for its column (millions of pounds), never cut off.</summary>
        private Ink Fit(string? text, Ink ink, float width)
        {
            var needed = _text.Measure(text, ink);
            return needed <= width || needed == 0 ? ink : ink with { Size = ink.Size * width / needed };
        }

        private List<string> Wrap(string text, Ink ink, float width)
        {
            var rows = new List<string>();
            foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
            {
                var row = "";
                foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var longer = row.Length == 0 ? word : $"{row} {word}";
                    if (_text.Measure(longer, ink) <= width)
                    {
                        row = longer;
                        continue;
                    }
                    if (row.Length > 0) rows.Add(row);
                    // A single word wider than the column (a code, a web address) is broken where it has to be.
                    row = word;
                    while (_text.Measure(row, ink) > width && row.Length > 1)
                    {
                        var take = row.Length - 1;
                        while (take > 1 && _text.Measure(row[..take], ink) > width) take--;
                        rows.Add(row[..take]);
                        row = row[take..];
                    }
                }
                if (row.Length > 0) rows.Add(row);
            }
            return rows.Count == 0 ? [""] : rows;
        }
    }
}
