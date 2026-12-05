using Application.Services.Products;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Vat;

/// <summary>
/// VAT in Lebanese pounds at the rate of the moment (the shop's LBP currency in its currencies list), saved on each sale and purchase
/// so a VAT return adds up stored figures and never re-converts with a later rate.
/// </summary>
public static class VatLbp
{
    /// <summary>The amount in whole Lebanese pounds; null when the shop has no active LBP currency (or the document's currency is unknown).</summary>
    public static async Task<decimal?> ConvertAsync(ErpDbContext db, decimal amount, int currencyId)
    {
        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var from = currencies.FirstOrDefault(c => c.Id == currencyId);
        var lbp = currencies.FirstOrDefault(c => c.Code == "LBP" && c.IsActive);
        return from is null || lbp is null ? null : Math.Round(PriceRules.ConvertViaUsd(amount, from, lbp), 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Lebanese pounds for one unit of <paramref name="currencyId"/> now (1 for LBP itself); null when the shop has no active LBP currency.</summary>
    public static async Task<decimal?> RateAsync(ErpDbContext db, int currencyId)
    {
        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var from = currencies.FirstOrDefault(c => c.Id == currencyId);
        var lbp = currencies.FirstOrDefault(c => c.Code == "LBP" && c.IsActive);
        return from is null || lbp is null ? null : PriceRules.ConvertViaUsd(1m, from, lbp);
    }
}
