using Application.Services.Products;
using Core.Entities.Sales;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Sales;

/// <summary>The currencies a cash drawer is counted in, and what one is worth in the shop's main currency at today's rates.</summary>
public sealed class DrawerMoney
{
    private readonly Dictionary<int, Currency> _byId;

    public DrawerMoney(IEnumerable<Currency>? currencies)
    {
        _byId = (currencies ?? []).ToDictionary(c => c.Id);
        Main = _byId.Values.FirstOrDefault(c => c.IsDefault) ?? _byId.Values.OrderBy(c => c.Id).FirstOrDefault();
    }

    public Currency? Main { get; }
    public int MainId => Main?.Id ?? 0;

    /// <summary>The main currency first, then dollars and pounds: what a shop here keeps in its drawer. Any other currency only shows once cash in it moved.</summary>
    public IEnumerable<Currency> Kept => _byId.Values.Where(IsKept).OrderByDescending(c => c.Id == MainId).ThenBy(c => c.Id);

    public static bool IsKept(Currency c) => c.IsDefault || (c.IsActive && (c.Code is "USD" or "LBP"));

    public Currency? Find(int id) => _byId.GetValueOrDefault(id);

    /// <summary>The currency's id, or the main one's for a row that names none (or one that no longer exists).</summary>
    public int IdOrMain(int? id) => id is { } known && _byId.ContainsKey(known) ? known : MainId;

    public decimal ToMain(decimal amount, int? currencyId)
    {
        var id = IdOrMain(currencyId);
        return id == MainId || Main is null ? amount : Math.Round(PriceRules.ConvertViaUsd(amount, _byId[id], Main), 2);
    }
}

public static class DrawerDropExtensions
{
    /// <summary>
    /// Says which notes a drop really took. Cash paid out in pounds comes off the drawer's pounds; a currency the drawer does not keep
    /// (a supplier paid in euros) leaves the drop in the main currency, as before.
    /// </summary>
    public static async Task<CashDrop> TakenInAsync(this CashDrop drop, ErpDbContext db, int currencyId, decimal amount)
    {
        var currency = await db.Currencies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == currencyId);
        if (currency is { IsDefault: false } && DrawerMoney.IsKept(currency))
        {
            drop.CurrencyId = currency.Id;
            drop.CurrencyAmount = amount;
        }
        return drop;
    }
}
