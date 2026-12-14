using Application.Services.Products;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Vat;

/// <summary>The shop's turnover over the last four quarters in pounds, against the turnover at which VAT registration becomes compulsory.</summary>
/// <param name="FromLocal">First local day counted.</param>
/// <param name="ToLocal">Last local day counted (today).</param>
/// <param name="AtTodaysRate">Sales that kept no rate of their day: converted at today's rate.</param>
public sealed record VatThresholdStatus(bool Registered, decimal TurnoverLbp, decimal ThresholdLbp, DateOnly FromLocal, DateOnly ToLocal, int AtTodaysRate)
{
    /// <summary>Share of the threshold reached, 0 to 1 and beyond.</summary>
    public decimal Share => ThresholdLbp == 0 ? 0 : TurnoverLbp / ThresholdLbp;

    /// <summary>"over" once past it, "near" from 80%, else "ok". A registered shop is always "ok".</summary>
    public string Level => Registered ? "ok" : Share >= 1 ? "over" : Share >= NearShare ? "near" : "ok";

    public const decimal NearShare = 0.8m;
}

public interface IVatThresholdService
{
    Task<VatThresholdStatus> CheckAsync();
}

/// <summary>
/// A business must register for VAT once its turnover over four consecutive quarters passes the threshold (VAT law no. 379/2001, art. 10;
/// LBP 5 billion since Budget Law 324 of 2024; importers and exporters register whatever their turnover). A shop that is not registered is told when it is getting close.
/// </summary>
public sealed class VatThresholdService(ErpDbContext db) : IVatThresholdService
{
    /// <summary>LBP 5,000,000,000. Change here if the law changes it.</summary>
    public const decimal ThresholdLbp = 5_000_000_000m;

    public async Task<VatThresholdStatus> CheckAsync()
    {
        var registered = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).Select(s => s.VatRegistered).FirstOrDefaultAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.UtcToLocal());
        var from = today.AddDays(1).AddYears(-1);
        var fromUtc = from.ToDateTime(TimeOnly.MinValue).LocalToUtc();

        var sales = await db.Receipts.AsNoTracking()
            .Where(r => !r.IsVoid && r.ReceiptDate >= fromUtc)
            .Select(r => new { r.CurrencyId, r.TotalAmount, r.LbpRate })
            .ToListAsync();
        var returns = await db.CreditNotes.AsNoTracking()
            .Where(n => n.CreditDate >= fromUtc)
            .Select(n => new { n.CurrencyId, n.Total, n.Receipt.LbpRate })
            .ToListAsync();

        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var lbp = currencies.FirstOrDefault(c => c.Code == "LBP" && c.IsActive);
        var atTodaysRate = 0;
        decimal Rate(int currencyId, decimal? saved)
        {
            if (saved is > 0 and { } rate) return rate;
            var currency = currencies.FirstOrDefault(c => c.Id == currencyId);
            if (currency?.Code == "LBP") return 1;
            if (currency is null || lbp is null) return 0;
            atTodaysRate++;
            return PriceRules.ConvertViaUsd(1m, currency, lbp);
        }

        var turnover = sales.Sum(s => s.TotalAmount * Rate(s.CurrencyId, s.LbpRate)) - returns.Sum(n => n.Total * Rate(n.CurrencyId, n.LbpRate));
        return new VatThresholdStatus(registered, Math.Round(turnover, 0), ThresholdLbp, from, today, atTodaysRate);
    }
}
