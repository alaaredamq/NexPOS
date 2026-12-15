using Application.IServices.Licensing;
using Core.IRepositories.PrinterTransport;

namespace Web.ShopNetwork;

/// <summary>Sends every print job, drawer signal and "which printers are there?" to the PC that asked: this one, or the extra PC behind the request.</summary>
public sealed class PcPrinterTransport(IPrinterTransport here, ICurrentPc pc, PcPrintJobs jobs) : IPrinterTransport
{
    public bool IsAvailable(string printerName)
        => pc.Id is { } id ? jobs.Run(id, PrintJobKind.IsAvailable, printerName)?.Ok == true : here.IsAvailable(printerName);

    public bool SendBytes(string printerName, byte[] data, string jobName, bool quickFail = false)
        => pc.Id is { } id
            ? jobs.Run(id, PrintJobKind.Bytes, printerName, jobName, bytes: data, quickFail: quickFail)?.Ok == true
            : here.SendBytes(printerName, data, jobName, quickFail);

    public bool SendString(string printerName, string content, string jobName)
        => pc.Id is { } id
            ? jobs.Run(id, PrintJobKind.Text, printerName, jobName, text: content)?.Ok == true
            : here.SendString(printerName, content, jobName);

    public List<string> GetAvailablePrinters()
        => pc.Id is { } id ? jobs.Run(id, PrintJobKind.Printers)?.Printers?.ToList() ?? [] : here.GetAvailablePrinters();
}
