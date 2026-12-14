using Core.Printing;

namespace Core.IRepositories.PrinterTransport;

public interface IInvoicePdfBuilder
{
    /// <summary>The invoice as an A4 PDF. A long one runs onto more pages, the column headings repeated on each.</summary>
    byte[] Build(InvoiceSheet invoice);
}
