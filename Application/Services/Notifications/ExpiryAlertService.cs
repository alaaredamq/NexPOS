using System.Globalization;
using System.Text.Json;
using Application.Services.Products;
using Core.Entities.Notifications;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Application.Services.Notifications;

public interface IExpiryAlertService
{
    /// <summary>
    /// One active alert per expiry batch that has units left and expires within the shop's alert period (or has expired): two batches of the
    /// same product that are both close each get their own, with their own quantity and date. An alert whose batch was used up, corrected
    /// away or moved out of the period is resolved. Returns how many alerts are active afterwards.
    /// </summary>
    Task<int> CheckAsync();

    /// <summary>How many days before an expiry date the shop is alerted.</summary>
    Task<int> GetAlertDaysAsync();

    /// <summary>Changes the alert period (0-365 days) and re-checks the alerts at once.</summary>
    Task<int> SetAlertDaysAsync(int days);
}

public sealed class ExpiryAlertService(ErpDbContext db, IExpiryBatchService batches, ILogger<ExpiryAlertService> logger) : IExpiryAlertService
{
    public async Task<int> GetAlertDaysAsync()
        => await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).Select(s => (int?)s.ExpiryAlertDays).FirstOrDefaultAsync() ?? 30;

    public async Task<int> SetAlertDaysAsync(int days)
    {
        var settings = await db.StoreSettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (settings is not null)
        {
            settings.ExpiryAlertDays = Math.Clamp(days, 0, 365);
            await db.SaveChangesAsync();
        }
        await CheckAsync();
        return await GetAlertDaysAsync();
    }

    public async Task<int> CheckAsync()
    {
        var days = await GetAlertDaysAsync();
        var due = (await batches.ListAsync(Math.Max(0, days), null)).ToDictionary(b => b.Id);

        var alerts = await db.Set<Alert>()
            .Where(a => a.Type == AlertType.ExpiredProduct && a.Status == AlertStatus.Active)
            .ToListAsync();
        var byBatch = new Dictionary<int, Alert>();
        foreach (var alert in alerts)
        {
            var batchId = BatchOf(alert);
            if (batchId is null) continue;
            if (!due.ContainsKey(batchId.Value) || byBatch.ContainsKey(batchId.Value))
            {
                // Used up, corrected away, out of the period now - or a duplicate: nothing left to act on.
                alert.Status = AlertStatus.Resolved;
                alert.ResolvedAt = DateTime.UtcNow;
                alert.UpdatedAt = DateTime.UtcNow;
                continue;
            }
            byBatch[batchId.Value] = alert;
        }

        foreach (var batch in due.Values)
        {
            var (title, message) = Text(batch);
            if (byBatch.TryGetValue(batch.Id, out var existing))
            {
                if (existing.Title != title || existing.Message != message)
                {
                    existing.Title = title;
                    existing.Message = message;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                continue;
            }

            db.Set<Alert>().Add(new Alert
            {
                Title = title,
                Message = message,
                Type = AlertType.ExpiredProduct,
                Status = AlertStatus.Active,
                CreatedAt = DateTime.UtcNow,
                Metadata = JsonSerializer.Serialize(new
                {
                    BatchId = batch.Id,
                    batch.ProductId,
                    ProductName = batch.ProductName,
                    ExpiryDate = batch.ExpiryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                }),
            });
        }

        await db.SaveChangesAsync();
        logger.LogInformation("Expiry alerts checked: {Count} batch(es) within {Days} day(s) or expired", due.Count, days);
        return due.Count;
    }

    private static (string Title, string Message) Text(ExpiryBatchRow b)
    {
        var quantity = b.Quantity.ToString("0.###", CultureInfo.InvariantCulture) + (string.IsNullOrWhiteSpace(b.Unit) || b.Unit == "piece" ? "" : $" {b.Unit}");
        var date = b.ExpiryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return b.DaysLeft < 0
            ? ($"Expired: {b.ProductName}", $"{quantity} of '{b.ProductName}' expired on {date}. Take them off the shelf.")
            : b.DaysLeft == 0
                ? ($"Expires today: {b.ProductName}", $"{quantity} of '{b.ProductName}' expire today ({date}).")
                : ($"Expiring soon: {b.ProductName}", $"{quantity} of '{b.ProductName}' expire on {date}, in {b.DaysLeft} day(s).");
    }

    private static int? BatchOf(Alert alert)
    {
        if (string.IsNullOrEmpty(alert.Metadata)) return null;
        try
        {
            using var doc = JsonDocument.Parse(alert.Metadata);
            return doc.RootElement.TryGetProperty("BatchId", out var id) && id.TryGetInt32(out var value) ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Runs the expiry alert check a minute after start-up and then every hour, so a date that comes into the alert period is noticed
/// even on a day nothing is sold.</summary>
public sealed class ExpiryAlertHostedService(IServiceScopeFactory scopes, ILogger<ExpiryAlertHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IExpiryAlertService>().CheckAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "The expiry alert check failed; it will run again in an hour");
            }

            try { await Task.Delay(TimeSpan.FromHours(1), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
