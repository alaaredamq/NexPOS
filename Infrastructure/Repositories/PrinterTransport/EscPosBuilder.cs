using System.Text;
using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.IRepositories.PrinterTransport;
using Core.Printing;
using SkiaSharp;

namespace Infrastructure.Repositories.PrinterTransport;

public class EscPosBuilder : IEscPosBuilder
{
    private const int PaperWidthDots = PrintRenderer.PaperWidth;
    private const float Margin = PrintRenderer.Margin;

    /// <summary>Font A columns on 80mm paper - the text-mode line width.</summary>
    private const int TextColumns = 48;

    /// <summary>Lines fed before the cut so the last printed line clears the cutter.</summary>
    private const byte FeedLinesBeforeCut = 5;

    /// <summary>
    /// Rows per raster command. A long report as one image would overflow most printers'
    /// receive buffer, so it is sent as consecutive bands that print seamlessly. A normal
    /// receipt is shorter than one band and goes out as a single command.
    /// </summary>
    private const int RasterBandRows = 1024;

    /// <summary>PDF points per printer dot: the 576-dot (72mm) print area at the printer's 203 dpi.</summary>
    private const float ReceiptPdfScale = 72f / 203f;
    private const float A4WidthPoints = 595.28f;
    private const float A4HeightPoints = 841.89f;

    /// <summary>
    /// A4 pages show the receipt-width layout smaller (so a page holds a useful number of rows,
    /// centred with a page margin) instead of blown up to the full sheet width.
    /// </summary>
    private const float A4Scale = 0.62f;
    private const float A4PageMarginPoints = 36f;

    /// <summary>PDF viewers refuse pages taller than 200 inches; stay well inside that.</summary>
    private const float MaxReceiptPageHeightPoints = 10000f;

    // Strict CP437 encoder: throws instead of silently writing '?' for characters the
    // printer's built-in code page can't represent - that's how we decide to rasterize.
    private static readonly Encoding Cp437Strict;

    // .NET Core/5+ only ships Unicode encodings out of the box; code page 437 (used for the
    // plain-text ESC/POS receipt path) needs this provider registered before it can be resolved.
    static EscPosBuilder()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Cp437Strict = Encoding.GetEncoding(437, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public byte[] BuildReceipt(Receipt receipt, StoreSettings? storeSettings = null)
        => BuildPrintJob(BuildReceiptDocument(receipt, storeSettings));

    public PrintDocument BuildReceiptDocument(Receipt receipt, StoreSettings? storeSettings = null)
        => new($"Receipt-{receipt.ReceiptNumber}", ReceiptLayouts.Build(ReceiptContent.Of(receipt, storeSettings), storeSettings?.ReceiptStyle));

    public byte[] BuildPrintJob(PrintDocument document)
    {
        var lines = document.Lines;
        return PrintsAsText(lines) ? EncodeLinesAsText(lines) : EncodeLinesAsImage(lines);
    }

    /// <summary>
    /// Both pins, one after the other: most drawers are wired to the first (pin 2), some to the second (pin 5), and the one nothing is
    /// wired to does nothing. 50 ms on, 500 ms off - the timing drawer makers ask for.
    /// </summary>
    public byte[] BuildDrawerPulse(PrinterMode? mode) => mode == PrinterMode.Label
        ? Encoding.ASCII.GetBytes("CASHDRAWER 0,25,250\r\nCASHDRAWER 1,25,250\r\n")
        : [0x1B, 0x40, 0x1B, 0x70, 0x00, 25, 250, 0x1B, 0x70, 0x01, 25, 250]; // ESC @, ESC p 0, ESC p 1

    /// <summary>Only plain lines in letters the printer has itself; anything else goes out as a picture.</summary>
    private static bool PrintsAsText(IReadOnlyList<PrintLine> lines)
        => lines.All(l => l.Look is null && l.Cells is null && CanPrintAsText(l.Text) && CanPrintAsText(l.Right));

    public byte[] BuildPreviewImage(PrintDocument document)
    {
        // A text job comes out in the printer's own letters (48 of them across), so the preview uses letters of that shape and width.
        using var bitmap = RenderBitmap(PrintsAsText(document.Lines) ? document.Lines.Select(AsPrinterText).ToList() : document.Lines);
        // The head burns a dot or it does not: the same cut-off as the raster job.
        var dots = bitmap.Pixels;
        for (var i = 0; i < dots.Length; i++) dots[i] = IsInk(dots[i]) ? SKColors.Black : SKColors.White;
        using var slip = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Gray8, SKAlphaType.Opaque)) { Pixels = dots };
        using var png = slip.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static PrintLine AsPrinterText(PrintLine line)
    {
        var letters = new PrintLook { Font = PrintFont.Mono, Size = 20.5f, Spacing = 1.45f };
        return line with
        {
            Look = line.Kind switch
            {
                PrintLineKind.Header => letters with { Size = 41f, Spacing = 1.2f },
                PrintLineKind.Separator => new PrintLook { Rule = PrintRule.Dashed, Before = 13, After = 13 },
                PrintLineKind.Bold => letters with { Bold = true },
                _ => letters,
            },
        };
    }

    /// <summary>The document for a 2-in-1 printer in label mode: the same picture the slip would be, sent as TSPL on continuous paper.</summary>
    public byte[] BuildLabelModeJob(PrintDocument document)
    {
        using var bitmap = RenderBitmap(document.Lines);
        return TsplLabelBuilder.ContinuousJob(bitmap);
    }

    public byte[] BuildPdf(PrintDocument document, PdfPaper paper = PdfPaper.Receipt)
    {
        var scale = paper == PdfPaper.A4 ? A4Scale : ReceiptPdfScale;
        var maxPageDots = (paper == PdfPaper.A4 ? A4HeightPoints - A4PageMarginPoints * 2 : MaxReceiptPageHeightPoints) / scale;
        var offsetX = paper == PdfPaper.A4 ? (A4WidthPoints - PaperWidthDots * scale) / 2 : 0f;
        var offsetY = paper == PdfPaper.A4 ? A4PageMarginPoints : 0f;

        using var renderer = new PrintRenderer();

        // Split into pages so no page outgrows maxPageDots. A receipt is one page; a long
        // report flows onto as many A4 pages as it needs.
        var pages = new List<List<PrintBlock>> { new() };
        var used = Margin * 2;
        foreach (var block in renderer.Layout(document.Lines))
        {
            if (used + block.Height > maxPageDots && pages[^1].Count > 0)
            {
                pages.Add([]);
                used = Margin * 2;
            }
            pages[^1].Add(block);
            used += block.Height;
        }

        using var stream = new SKDynamicMemoryWStream();
        using (var pdf = SKDocument.CreatePdf(stream))
        {
            foreach (var blocks in pages)
            {
                // A4 pages are always full size; a receipt page is only as tall as its content.
                var (pageWidthPoints, pageHeightPoints) = paper == PdfPaper.A4
                    ? (A4WidthPoints, A4HeightPoints)
                    : (PaperWidthDots * scale, (Margin * 2 + blocks.Sum(b => b.Height)) * scale);

                using var canvas = pdf.BeginPage(pageWidthPoints, pageHeightPoints);
                canvas.Translate(offsetX, offsetY);
                canvas.Scale(scale);
                DrawBlocks(canvas, blocks);
                pdf.EndPage();
            }
            pdf.Close();
        }

        using var data = stream.DetachAsData();
        return data.ToArray();
    }

    public string BuildPreviewText(Receipt receipt, StoreSettings? storeSettings = null)
    {
        var sb = new StringBuilder();
        // Plain text has no styles: always the Classic layout.
        foreach (var line in ReceiptLayouts.Classic(ReceiptContent.Of(receipt, storeSettings)))
        {
            sb.AppendLine(line.Kind switch
            {
                PrintLineKind.Separator => new string('-', TextColumns),
                PrintLineKind.Spacer => "",
                _ when line.Right != null => FormatRow(line.Text, line.Right),
                _ when line.Align == PrintAlign.Center => line.Text.PadLeft((TextColumns + line.Text.Length) / 2),
                _ => line.Text,
            });
        }
        return sb.ToString();
    }

    public bool RequiresImage(string text) => !CanPrintAsText(text);

    public byte[] BuildTextImage(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Select(t => t.Length == 0 ? PrintLine.Spacer() : PrintLine.Plain(t))
            .ToList();
        return EncodeLinesAsImage(lines);
    }

    private static bool CanPrintAsText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return true;
        try
        {
            Cp437Strict.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static string FormatRow(string left, string right)
    {
        var spaces = Math.Max(1, TextColumns - left.Length - right.Length);
        return left + new string(' ', spaces) + right;
    }

    private static byte[] EncodeLinesAsText(IReadOnlyList<PrintLine> lines)
    {
        var sb = new StringBuilder();
        const string ESC = "\x1B";
        const string GS = "\x1D";

        sb.Append(ESC + "@");
        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case PrintLineKind.Separator:
                    sb.Append(ESC + "a\x00");
                    sb.AppendLine(new string('-', TextColumns));
                    continue;
                case PrintLineKind.Spacer:
                    sb.AppendLine();
                    continue;
                case PrintLineKind.Header:
                    sb.Append(ESC + "a\x01");
                    sb.Append(GS + "!\x11"); // Double height and width
                    sb.AppendLine(line.Text);
                    sb.Append(GS + "!\x00");
                    continue;
            }

            sb.Append(ESC + "a" + (line.Right == null && line.Align == PrintAlign.Center ? "\x01" : "\x00"));
            if (line.Kind == PrintLineKind.Bold) sb.Append(ESC + "E\x01");
            sb.AppendLine(line.Right != null ? FormatRow(line.Text, line.Right) : line.Text);
            if (line.Kind == PrintLineKind.Bold) sb.Append(ESC + "E\x00");
        }

        sb.Append(ESC + "a\x00");
        sb.Append(ESC + "d" + (char)FeedLinesBeforeCut);
        sb.Append(GS + "V\x01"); // Cut paper

        return Cp437Strict.GetBytes(sb.ToString());
    }

    /// <summary>
    /// Arabic (incl. presentation forms) - needs HarfBuzz shaping and right-to-left layout
    /// when drawn into the receipt image.
    /// </summary>
    internal static bool ContainsArabic(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;

        foreach (var c in text)
        {
            if (IsArabic(c)) return true;
        }
        return false;
    }

    internal static bool IsArabic(char c) =>
        (c >= 0x0600 && c <= 0x06FF) ||
        (c >= 0x0750 && c <= 0x077F) ||
        (c >= 0xFB50 && c <= 0xFDFF) ||
        (c >= 0xFE70 && c <= 0xFEFF);

    private static byte[] EncodeLinesAsImage(IReadOnlyList<PrintLine> lines)
    {
        using var bitmap = RenderBitmap(lines);
        return EncodeRaster(bitmap);
    }

    private static SKBitmap RenderBitmap(IReadOnlyList<PrintLine> lines)
    {
        using var renderer = new PrintRenderer();
        var blocks = renderer.Layout(lines);
        var height = Margin * 2 + blocks.Sum(b => b.Height);

        using var surface = SKSurface.Create(new SKImageInfo(PaperWidthDots, (int)Math.Ceiling(height), SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        DrawBlocks(surface.Canvas, blocks);

        using var image = surface.Snapshot();
        return SKBitmap.FromImage(image);
    }

    private static void DrawBlocks(SKCanvas canvas, IEnumerable<PrintBlock> blocks)
    {
        var y = Margin;
        foreach (var block in blocks)
        {
            block.Draw(canvas, y);
            y += block.Height;
        }
    }

    private static bool IsInk(SKColor pixel) => (pixel.Red * 299 + pixel.Green * 587 + pixel.Blue * 114) / 1000 < 160;

    /// <summary>
    /// Encodes a bitmap as ESC/POS "GS v 0" raster print commands - the modern, simpler raster
    /// command supported by virtually all ESC/POS thermal printers (replaces the old strip-based
    /// "ESC *" bit-image mode this file used to build). Tall images go out as consecutive bands.
    /// </summary>
    private static byte[] EncodeRaster(SKBitmap bitmap)
    {
        var result = new List<byte>();
        result.AddRange(new byte[] { 0x1B, 0x40 }); // Initialize printer
        result.AddRange(RasterBands(bitmap));
        result.AddRange(new byte[] { 0x1B, (byte)'d', FeedLinesBeforeCut }); // Feed past the cutter
        result.AddRange(new byte[] { 0x1D, (byte)'V', 0x01 }); // Cut paper
        return result.ToArray();
    }

    /// <summary>The picture as <c>GS v 0</c> raster bands, nothing before or after (no initialise, no cut).</summary>
    internal static byte[] RasterBands(SKBitmap bitmap)
    {
        var widthBytes = (bitmap.Width + 7) / 8;
        var result = new List<byte>(widthBytes * bitmap.Height + 64);
        var dots = bitmap.Pixels;

        for (var top = 0; top < bitmap.Height; top += RasterBandRows)
        {
            var rows = Math.Min(RasterBandRows, bitmap.Height - top);
            var data = new byte[widthBytes * rows];

            for (int py = 0; py < rows; py++)
            {
                for (int px = 0; px < bitmap.Width; px++)
                {
                    if (IsInk(dots[(top + py) * bitmap.Width + px]))
                    {
                        data[py * widthBytes + (px >> 3)] |= (byte)(0x80 >> (px & 7));
                    }
                }
            }

            result.AddRange(new byte[]
            {
                0x1D, (byte)'v', (byte)'0', 0, // GS v 0, normal mode
                (byte)(widthBytes & 0xFF), (byte)((widthBytes >> 8) & 0xFF),
                (byte)(rows & 0xFF), (byte)((rows >> 8) & 0xFF),
            });
            result.AddRange(data);
        }

        return result.ToArray();
    }
}
