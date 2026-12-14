using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.Printing;

namespace Core.IRepositories.PrinterTransport;

public interface IEscPosBuilder
{
    /// <summary>
    /// Builds a ready-to-send ESC/POS print job for the receipt. Uses fast plain-text mode
    /// (codepage 437) when every character on the receipt fits that code page; otherwise
    /// renders the receipt as an image (via SkiaSharp, with proper Arabic shaping/RTL) - e.g.
    /// Arabic store/customer/item names or a currency symbol like "ل.ل", which codepage 437
    /// would print as "?".
    /// </summary>
    byte[] BuildReceipt(Receipt receipt, StoreSettings? storeSettings = null);

    /// <summary>The receipt's lines in the style picked in the store settings (<see cref="ReceiptStyles"/>), ready to be printed (<see cref="BuildPrintJob"/>) or saved as a PDF (<see cref="BuildPdf"/>).</summary>
    PrintDocument BuildReceiptDocument(Receipt receipt, StoreSettings? storeSettings = null);

    /// <summary>ESC/POS job for any document - same text-vs-image choice as <see cref="BuildReceipt"/>.</summary>
    byte[] BuildPrintJob(PrintDocument document);

    /// <summary>The document for a 2-in-1 printer in label mode (it ignores ESC/POS there): its picture as TSPL on continuous paper.</summary>
    byte[] BuildLabelModeJob(PrintDocument document);

    /// <summary>The signal that opens the cash drawer plugged into the printer, in the language the printer is listening for. Goes in front of a job, or alone.</summary>
    byte[] BuildDrawerPulse(PrinterMode? mode);

    /// <summary>
    /// The document as a PDF with the same layout (and Arabic shaping) as the printed slip.
    /// Receipt paper gives one receipt-width page; A4 paginates long reports.
    /// </summary>
    byte[] BuildPdf(PrintDocument document, PdfPaper paper = PdfPaper.Receipt);

    /// <summary>The document as a PNG, dot for dot what the head burns onto the paper: for the settings page's preview of a receipt style.</summary>
    byte[] BuildPreviewImage(PrintDocument document);

    /// <summary>The receipt in the Classic layout as plain Unicode text, for on-screen previews (text has no styles).</summary>
    string BuildPreviewText(Receipt receipt, StoreSettings? storeSettings = null);

    /// <summary>True when the text has characters codepage 437 can't print (e.g. Arabic).</summary>
    bool RequiresImage(string text);

    /// <summary>Renders free-form text (one printed line per text line) as an image print job.</summary>
    byte[] BuildTextImage(string text);
}
