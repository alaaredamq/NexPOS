using Application.Services.Products;
using Core.Entities.Finance;
using Core.Entities.Sales;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Reports;

public sealed record ProfitLossCategory(string Category, decimal Amount);

/// <param name="Month"><c>yyyy-MM</c>, local.</param>
public sealed record ProfitLossMonth(string Month, decimal NetSales, decimal CostOfGoods, decimal Expenses)
{
    public decimal NetProfit => NetSales - CostOfGoods - Expenses;
}

/// <summary>
/// Profit and loss of a period, in the shop's main currency (other currencies converted at today's rates).
/// </summary>
/// <param name="SalesInclVat">What customers paid (after discounts), VAT included.</param>
/// <param name="Returns">What went back to customers on returns made in the period (credit notes), VAT included.</param>
/// <param name="Vat">The VAT inside the sales less the VAT given back on returns: the state's money, not the shop's.</param>
/// <param name="Discounts">Discounts given on those sales (already taken off <paramref name="SalesInclVat"/>; shown for information).</param>
/// <param name="CostOfGoods">What the goods sold cost: each line's cost saved at the sale, or the product's cost price today for older sales;
/// less the cost of returned goods that went back on the shelf (thrown-away returns stay a cost).</param>
/// <param name="Expenses">Recorded expenses, before their VAT when the shop could claim it back.</param>
/// <param name="EstimatedCostLines">Sale lines from before costs were saved with the sale: their cost is today's cost price.</param>
/// <param name="MissingCostLines">Sale lines whose product has no cost price at all: counted at no cost, so profit is overstated.</param>
public sealed record ProfitLoss(
    string CurrencyCode,
    string CurrencyNotation,
    int SalesCount,
    decimal SalesInclVat,
    decimal Returns,
    decimal Vat,
    decimal Discounts,
    decimal CostOfGoods,
    decimal Expenses,
    IReadOnlyList<ProfitLossCategory> ExpensesByCategory,
    IReadOnlyList<ProfitLossMonth> Months,
    int EstimatedCostLines,
    int MissingCostLines)
{
    public decimal NetSales => SalesInclVat - Returns - Vat;
    public decimal GrossProfit => NetSales - CostOfGoods;
    public decimal NetProfit => GrossProfit - Expenses;
}

public interface IProfitLossService
{
    /// <summary>The profit and loss of the UTC instants <paramref name="fromUtc"/> to <paramref name="toUtc"/> (both inclusive).</summary>
    Task<ProfitLoss> BuildAsync(DateTime fromUtc, DateTime toUtc);
}

/// <summary>
/// Sales (receipts that were not voided) less their VAT, less what the goods cost, less the period's expenses. Purchases are not costs
/// here: stock bought is an asset until it is sold, and then it is the cost of goods.
/// </summary>
public sealed class ProfitLossService(ErpDbContext db) : IProfitLossService
{
    public async Task<ProfitLoss> BuildAsync(DateTime fromUtc, DateTime toUtc)
    {
        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).First();
        decimal ToMain(decimal amount, int currencyId)
            => currencies.FirstOrDefault(c => c.Id == currencyId) is { } from ? PriceRules.ConvertViaUsd(amount, from, main) : amount;

        var receipts = await db.Set<Receipt>().AsNoTracking()
            .Include(r => r.ReceiptItems).ThenInclude(i => i.Product)
            .Where(r => !r.IsVoid && !r.IsDeleted && r.ReceiptDate >= fromUtc && r.ReceiptDate <= toUtc)
            .ToListAsync();

        var expenses = await db.Expenses.AsNoTracking()
            .Where(e => e.Status == ExpenseStatus.Recorded && e.ExpenseDate >= fromUtc && e.ExpenseDate <= toUtc)
            .ToListAsync();

        var months = new Dictionary<string, (decimal Net, decimal Cost, decimal Expenses)>();
        void AddMonth(DateTime utc, decimal net = 0, decimal cost = 0, decimal expense = 0)
        {
            var key = utc.UtcToLocal().ToString("yyyy-MM");
            var m = months.GetValueOrDefault(key);
            months[key] = (m.Net + net, m.Cost + cost, m.Expenses + expense);
        }

        decimal salesInclVat = 0, vat = 0, discounts = 0, costOfGoods = 0;
        int estimated = 0, missing = 0;
        foreach (var r in receipts)
        {
            var paid = ToMain(r.TotalAmount, r.CurrencyId);
            var tax = r.TaxIncluded ? ToMain(r.TaxAmount, r.CurrencyId) : 0;
            salesInclVat += paid;
            vat += tax;
            discounts += ToMain(r.DiscountAmount, r.CurrencyId);

            decimal cost = 0;
            foreach (var item in r.ReceiptItems.Where(i => !i.IsDeleted))
            {
                if (item.UnitCost is { } unitCost)
                {
                    cost += ToMain(unitCost * item.Quantity, r.CurrencyId);
                }
                else if (item.Product?.CostPrice is { } today)
                {
                    // A sale from before costs were saved with it: today's cost price, in the product's own currency.
                    cost += ToMain(today * item.Quantity, item.Product.CurrencyId);
                    estimated++;
                }
                else
                {
                    missing++;
                }
            }
            costOfGoods += cost;
            AddMonth(r.ReceiptDate, net: paid - tax, cost: cost);
        }

        // A VAT-registered shop gets the VAT on its bills back, so its expense is what is left (VatAmount is 0 otherwise).
        var expenseRows = expenses.Select(e => (e.Category, e.ExpenseDate, Amount: ToMain(e.Amount - e.VatAmount, e.CurrencyId))).ToList();
        foreach (var e in expenseRows) AddMonth(e.ExpenseDate, expense: e.Amount);

        // Returns count on the day they were made, like the VAT return. Goods put back on the shelf are stock again, not a cost.
        var returns = await db.CreditNotes.AsNoTracking().Include(n => n.Items).Include(n => n.Receipt)
            .Where(n => n.CreditDate >= fromUtc && n.CreditDate <= toUtc)
            .ToListAsync();
        decimal returned = 0;
        foreach (var n in returns)
        {
            var back = ToMain(n.Total, n.CurrencyId);
            var tax = n.Receipt.TaxIncluded ? ToMain(n.TaxAmount, n.CurrencyId) : 0;
            var restockedCost = ToMain(n.Items.Where(i => i.Restocked).Sum(i => i.Cost ?? 0), n.CurrencyId);
            returned += back;
            vat -= tax;
            costOfGoods -= restockedCost;
            AddMonth(n.CreditDate, net: -(back - tax), cost: -restockedCost);
        }

        return new ProfitLoss(
            main.Code,
            main.Notation,
            receipts.Count,
            Round(salesInclVat),
            Round(returned),
            Round(vat),
            Round(discounts),
            Round(costOfGoods),
            Round(expenseRows.Sum(e => e.Amount)),
            expenseRows.GroupBy(e => e.Category)
                .Select(g => new ProfitLossCategory(g.Key, Round(g.Sum(e => e.Amount))))
                .OrderByDescending(c => c.Amount).ToList(),
            months.OrderBy(m => m.Key, StringComparer.Ordinal)
                .Select(m => new ProfitLossMonth(m.Key, Round(m.Value.Net), Round(m.Value.Cost), Round(m.Value.Expenses))).ToList(),
            estimated,
            missing);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
