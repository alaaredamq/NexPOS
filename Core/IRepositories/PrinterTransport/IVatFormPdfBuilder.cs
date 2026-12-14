using Core.Printing;

namespace Core.IRepositories.PrinterTransport;

public interface IVatFormPdfBuilder
{
    /// <summary>The VAT declaration worksheet as a one-page A4 PDF.</summary>
    byte[] Build(VatFormSheet form);
}
