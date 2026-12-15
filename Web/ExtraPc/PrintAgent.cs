using Core.IRepositories.PrinterTransport;
using Web.ShopNetwork;

namespace Web.ExtraPc;

/// <summary>Prints on this PC what the main PC prepared for it: keeps asking for the next job and reports how each went.</summary>
public sealed class PrintAgent(MainPcClient mainPc, ThisPc thisPc, IPrinterTransport printers, ILogger<PrintAgent> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (thisPc.Link is null || !mainPc.IsUp || mainPc.RefusedWith is not null)
            {
                await Pause(stoppingToken);
                continue;
            }
            try
            {
                using var line = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, mainPc.Line);
                using var request = new HttpRequestMessage(HttpMethod.Get, (Uri?)null);
                using var response = await mainPc.SendAsync(request, PcProtocol.NextJob, line.Token);
                if (response.StatusCode == System.Net.HttpStatusCode.NoContent) continue;
                if (!response.IsSuccessStatusCode)
                {
                    await Pause(stoppingToken);
                    continue;
                }
                if (await response.Content.ReadFromJsonAsync<PrintJob>(PcProtocol.Json, line.Token) is not { } job) continue;

                var result = await Task.Run(() => Do(job), CancellationToken.None);
                using var done = new HttpRequestMessage(HttpMethod.Post, (Uri?)null) { Content = JsonContent.Create(result, options: PcProtocol.Json) };
                using var _ = await mainPc.SendAsync(done, PcProtocol.JobDone, line.Token);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                if (e is not (HttpRequestException or OperationCanceledException or IOException)) logger.LogError(e, "Printing for the main PC failed");
                await Pause(stoppingToken);
            }
        }
    }

    private PrintJobResult Do(PrintJob job)
    {
        try
        {
            return job.Kind switch
            {
                PrintJobKind.Bytes => new PrintJobResult(job.Id, printers.SendBytes(job.Printer, job.Bytes ?? [], job.Name, job.QuickFail)),
                PrintJobKind.Text => new PrintJobResult(job.Id, printers.SendString(job.Printer, job.Text ?? "", job.Name)),
                PrintJobKind.IsAvailable => new PrintJobResult(job.Id, printers.IsAvailable(job.Printer)),
                PrintJobKind.Printers => new PrintJobResult(job.Id, true, printers.GetAvailablePrinters()),
                _ => new PrintJobResult(job.Id, false), // from a newer main PC
            };
        }
        catch (Exception e)
        {
            logger.LogError(e, "Print job {Name} failed", job.Name);
            return new PrintJobResult(job.Id, false);
        }
    }

    private static async Task Pause(CancellationToken ct)
    {
        try { await Task.Delay(1000, ct); }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
