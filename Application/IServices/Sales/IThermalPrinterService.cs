using System.Drawing;
using Core.Entities.Sales;
using Core.Printing;

namespace Application.IServices.Sales;

public interface IThermalPrinterService
{
    bool IsPrinterAvailable(string? printerName = null);
    /// <param name="quickFail">The automatic print after a sale: don't make the cashier wait on a printer that just failed (see <c>IPrinterTransport.SendBytes</c>).</param>
    /// <param name="cashSale">The receipt of a cash sale that was just made: it also opens the cash drawer plugged into the printer, unless the
    /// shop turned that off. Never set for a reprint - the drawer opens on cash sales only.</param>
    Task<bool> PrintReceiptAsync(Receipt receipt, string? printerName = null, bool quickFail = false, bool cashSale = false);

    /// <summary>Opens the drawer for a cash sale whose receipt is not printed (no-op when the shop turned it off). Never throws.</summary>
    Task<bool> OpenDrawerForCashSaleAsync();

    /// <summary>Opens the drawer plugged into this printer, so a shop can check it from Settings. False when the printer did not take it.</summary>
    Task<bool> TestDrawerAsync(string printerName);
    Task<bool> PrintTextAsync(string text, string? printerName = null);
    Task<bool> PrintDirectReceiptAsync(Order order, string? printerName = null);
    string PreviewReceiptContent(Order order);

    /// <summary>The printable lines of a receipt, reloaded with its items, cashier and currency.</summary>
    Task<PrintDocument> GetReceiptDocumentAsync(Receipt receipt);

    /// <summary>A PNG of how <paramref name="receipt"/> would come out of the printer with these store settings, saved or not (the settings page's preview).</summary>
    byte[] PreviewReceiptImage(Receipt receipt, Core.Entities.Configuration.StoreSettings storeSettings);

    /// <summary>The printable lines of an order's receipt (its stored receipt, or one built from the order).</summary>
    Task<PrintDocument> GetOrderReceiptDocumentAsync(Order order);

    /// <summary>
    /// Sends any document to the receipt printer chosen in Settings (or <paramref name="printerName"/>).
    /// Returns false - never throws - when the printer rejects the job or isn't there.
    /// </summary>
    Task<bool> PrintDocumentAsync(PrintDocument document, string? printerName = null, string jobName = "Coduo POS Document", bool quickFail = false);

    /// <summary>The same document as a PDF file - what the "PDF" option of every print menu returns.</summary>
    byte[] GeneratePdf(PrintDocument document, PdfPaper paper = PdfPaper.Receipt);

    /// <summary>
    /// Lists printers installed on this machine, for the Settings printer picker.
    /// </summary>
    List<string> GetAvailablePrinters();

    /// <summary>The receipt printer chosen at the extra PC behind this request; empty when it has not chosen. Only call it for an extra PC.</summary>
    Task<string> GetExtraPcPrinterAsync();

    Task SetExtraPcPrinterAsync(string printerName);

    /// <summary>Each printer's mode as set on the Printers page (see <see cref="Core.Printing.PrinterModes"/>); unlisted printers have none.</summary>
    Task<IReadOnlyDictionary<string, Core.Printing.PrinterMode>> GetPrinterModesAsync();

    /// <summary>Records the mode a printer is set to (null forgets it, back to each job's default).</summary>
    Task SetPrinterModeAsync(string printerName, Core.Printing.PrinterMode? mode);

    /// <summary>The printer's recorded mode, or null when none was set.</summary>
    Task<Core.Printing.PrinterMode?> GetPrinterModeAsync(string printerName);

    /// <summary>
    /// Prints a short test slip to the given printer, so a client can confirm their choice
    /// from Settings without ringing up a real sale.
    /// </summary>
    Task<bool> TestPrintAsync(string printerName);
}
