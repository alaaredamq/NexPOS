using Application.Services.Products;
using Core.Entities.Products;
using Core.Entities.Purchasing;
using Core.Entities.Sales;
using Core.Enum;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Reports;

/// <summary>One sale line of the product. Money in the receipt's own currency; <see cref="Total"/> is the line's share of what the
/// customer paid (a discount on the whole receipt is spread over its lines).</summary>
public sealed record ProductSaleLine(
    int ReceiptId, string ReceiptNumber, DateTime DateUtc, string? Customer, decimal Quantity, decimal UnitPrice, decimal Total,
    string CurrencyNotation);

/// <summary>One purchase line of the product, in the purchase's currency.</summary>
public sealed record ProductPurchaseLine(
    int PurchaseId, string Number, DateTime DateUtc, string Supplier, decimal Quantity, decimal UnitCost, decimal Total, string CurrencyNotation);

/// <param name="Date">Local day, <c>yyyy-MM-dd</c>.</param>
public sealed record ProductSalesDay(string Date, decimal Quantity, decimal NetSales);

/// <summary>
/// The product's stock over the period, worked back from today's stock through the product history: what it was at the start, what came in
/// and went out (by kind), and what it was at the end. Quantities in the product's unit.
/// </summary>
/// <param name="AdjustedIn">Units added by hand, a stock figure typed higher, or the opening stock of a product created in the period.</param>
/// <param name="AdjustedOut">Units removed by hand or a stock figure typed lower.</param>
public sealed record ProductStockMovement(
    decimal Opening, decimal Received, decimal Sold, decimal Returned, decimal AdjustedIn, decimal AdjustedOut, decimal Closing);

/// <summary>
/// One product over a period: how much of it sold and for what (net of VAT, in the shop's main currency at today's rates), what it cost,
/// the profit, its stock movement, its sales day by day, and the sale and purchase lines behind those figures.
/// </summary>
/// <param name="Receipts">Receipts (not voided) with this product on them.</param>
/// <param name="SalesInclVat">What customers paid for it, VAT included, after discounts.</param>
/// <param name="EstimatedCostLines">Sale lines from before costs were saved with the sale: their cost is today's cost price.</param>
/// <param name="MissingCostLines">Sale lines with no cost known at all: counted at no cost, so profit is overstated.</param>
/// <param name="SaleLines">Newest first, at most <see cref="ProductReportService.MaxLines"/> (<see cref="SaleLineCount"/> is the full count).</param>
public sealed record ProductReport(
    int ProductId,
    string Name,
    string? Barcode,
    string? Unit,
    string? Category,
    decimal StockNow,
    string CurrencyCode,
    string CurrencyNotation,
    int Receipts,
    decimal QuantitySold,
    decimal SalesInclVat,
    decimal Vat,
    decimal CostOfGoods,
    int EstimatedCostLines,
    int MissingCostLines,
    ProductStockMovement Stock,
    IReadOnlyList<ProductSalesDay> Days,
    int SaleLineCount,
    IReadOnlyList<ProductSaleLine> SaleLines,
    IReadOnlyList<ProductPurchaseLine> PurchaseLines)
{
    public decimal NetSales => SalesInclVat - Vat;
    public decimal Profit => NetSales - CostOfGoods;
    /// <summary>Profit as a percentage of net sales; null with no sales.</summary>
    public decimal? MarginPercent => NetSales == 0 ? null : Math.Round(Profit / NetSales * 100, 1);
    /// <summary>Average price paid per unit, VAT included; null with nothing sold.</summary>
    public decimal? AveragePrice => QuantitySold == 0 ? null : Math.Round(SalesInclVat / QuantitySold, 2);
}

public interface IProductReportService
{
    /// <summary>The report of the UTC instants <paramref name="fromUtc"/> to <paramref name="toUtc"/> (both inclusive); null for an unknown product.</summary>
    Task<ProductReport?> BuildAsync(int productId, DateTime fromUtc, DateTime toUtc);
}

public sealed class ProductReportService(ErpDbContext db) : IProductReportService
{
    /// <summary>The most sale lines a report lists (the totals always count them all).</summary>
    public const int MaxLines = 500;

    public async Task<ProductReport?> BuildAsync(int productId, DateTime fromUtc, DateTime toUtc)
    {
        var product = await db.Products.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == productId);
        if (product is null) return null;

        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).First();
        decimal ToMain(decimal amount, int currencyId)
            => currencies.FirstOrDefault(c => c.Id == currencyId) is { } from ? PriceRules.ConvertViaUsd(amount, from, main) : amount;
        string Notation(int currencyId) => currencies.FirstOrDefault(c => c.Id == currencyId)?.Notation ?? main.Notation;

        // Whole receipts: a discount on the receipt is spread over all of its lines, so this product's share needs the other lines too.
        var receipts = await db.Set<Receipt>().AsNoTracking()
            .Include(r => r.ReceiptItems)
            .Include(r => r.Customer)
            .Where(r => !r.IsVoid && !r.IsDeleted && r.ReceiptDate >= fromUtc && r.ReceiptDate <= toUtc
                && r.ReceiptItems.Any(i => i.ProductId == productId && !i.IsDeleted))
            .ToListAsync();

        decimal quantity = 0, paid = 0, vat = 0, cost = 0;
        int estimated = 0, missing = 0;
        var lines = new List<ProductSaleLine>();
        var days = new SortedDictionary<string, (decimal Quantity, decimal Net)>(StringComparer.Ordinal);
        foreach (var r in receipts)
        {
            var items = r.ReceiptItems.Where(i => !i.IsDeleted).ToList();
            var linesTotal = items.Sum(i => i.LineTotal);
            foreach (var item in items.Where(i => i.ProductId == productId))
            {
                var share = linesTotal == 0 ? 0 : Math.Round(r.TotalAmount * item.LineTotal / linesTotal, 2);
                var lineVat = r.TaxIncluded ? item.TaxAmount : 0;
                var shareMain = ToMain(share, r.CurrencyId);
                var vatMain = ToMain(lineVat, r.CurrencyId);

                quantity += item.Quantity;
                paid += shareMain;
                vat += vatMain;
                if (item.UnitCost is { } unitCost)
                {
                    cost += ToMain(unitCost * item.Quantity, r.CurrencyId);
                }
                else if (product.CostPrice is { } today)
                {
                    cost += ToMain(today * item.Quantity, product.CurrencyId);
                    estimated++;
                }
                else
                {
                    missing++;
                }

                var day = r.ReceiptDate.UtcToLocal().ToString("yyyy-MM-dd");
                var d = days.GetValueOrDefault(day);
                days[day] = (d.Quantity + item.Quantity, d.Net + shareMain - vatMain);

                var customer = !string.IsNullOrWhiteSpace(r.CustomerName)
                    ? r.CustomerName
                    : r.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : null;
                lines.Add(new ProductSaleLine(r.Id, r.ReceiptNumber ?? "", r.ReceiptDate, customer, item.Quantity, item.UnitPrice, share,
                    Notation(r.CurrencyId)));
            }
        }

        var purchases = await db.Set<PurchaseItem>().AsNoTracking()
            .Where(i => i.ProductId == productId && i.Purchase.Status != PurchaseStatus.Cancelled
                && i.Purchase.PurchaseDate >= fromUtc && i.Purchase.PurchaseDate <= toUtc)
            .Select(i => new
            {
                i.PurchaseId,
                i.Purchase.PurchaseDate,
                Supplier = i.Purchase.Supplier.Name,
                i.Quantity,
                i.UnitCost,
                i.LineTotal,
                i.Purchase.CurrencyId,
            })
            .ToListAsync();

        return new ProductReport(
            product.Id,
            product.Name,
            string.IsNullOrWhiteSpace(product.Barcode) ? null : product.Barcode,
            string.IsNullOrWhiteSpace(product.Unit) ? null : product.Unit,
            product.Category?.Name,
            product.StockQuantity,
            main.Code,
            main.Notation,
            receipts.Count,
            quantity,
            Round(paid),
            Round(vat),
            Round(cost),
            estimated,
            missing,
            await StockMovementAsync(product, fromUtc, toUtc),
            days.Select(d => new ProductSalesDay(d.Key, d.Value.Quantity, Round(d.Value.Net))).ToList(),
            lines.Count,
            lines.OrderByDescending(l => l.DateUtc).ThenByDescending(l => l.ReceiptId).Take(MaxLines).ToList(),
            purchases.OrderByDescending(p => p.PurchaseDate).ThenByDescending(p => p.PurchaseId)
                .Select(p => new ProductPurchaseLine(p.PurchaseId, Purchase.FormatNumber(p.PurchaseId), p.PurchaseDate, p.Supplier, p.Quantity, p.UnitCost, p.LineTotal,
                    Notation(p.CurrencyId)))
                .ToList());
    }

    /// <summary>
    /// Today's stock is the truth; the history explains how it got there. Going back from today: the stock at the end of the period is today's
    /// less everything that moved after it, and the stock at its start is that less everything that moved in it. A product whose stock was
    /// set without history lines (demo data) keeps those units in the opening figure.
    /// </summary>
    private async Task<ProductStockMovement> StockMovementAsync(Product product, DateTime fromUtc, DateTime toUtc)
    {
        var moves = await db.ProductHistories.AsNoTracking()
            .Where(h => h.ProductId == product.Id && h.QuantityChange != null && h.CreatedAt >= fromUtc)
            .Select(h => new { h.Type, Change = h.QuantityChange!.Value, h.CreatedAt })
            .ToListAsync();

        var after = moves.Where(m => m.CreatedAt > toUtc).Sum(m => m.Change);
        var inPeriod = moves.Where(m => m.CreatedAt <= toUtc).ToList();
        var closing = product.StockQuantity - after;
        var opening = closing - inPeriod.Sum(m => m.Change);
        var elsewhere = 0m;

        // A pack's stock also moves when its single product does, with no line in the pack's own history: the single's history gives the true
        // figures at both ends, and what the pack's own lines do not explain counts as adjusted.
        if (product.SharesSingleStock)
        {
            var (sourceId, each) = await PackStock.SourceAsync(db, product.Id);
            var single = await db.ProductHistories.AsNoTracking()
                .Where(h => h.ProductId == sourceId && h.QuantityChange != null && h.CreatedAt >= fromUtc)
                .Select(h => new { Change = h.QuantityChange!.Value, h.CreatedAt })
                .ToListAsync();
            var now = await db.Products.AsNoTracking().Where(p => p.Id == sourceId).Select(p => p.StockQuantity).FirstOrDefaultAsync();
            var atEnd = now - single.Where(m => m.CreatedAt > toUtc).Sum(m => m.Change);
            var atStart = atEnd - single.Where(m => m.CreatedAt <= toUtc).Sum(m => m.Change);
            closing = Math.Max(0, Math.Floor(atEnd / each));
            opening = Math.Max(0, Math.Floor(atStart / each));
            elsewhere = closing - opening - inPeriod.Sum(m => m.Change);
        }

        decimal Sum(Func<ProductHistoryType, bool> type, int sign) =>
            inPeriod.Where(m => type(m.Type) && Math.Sign(m.Change) == sign).Sum(m => Math.Abs(m.Change));

        var received = Sum(t => t == ProductHistoryType.Received, 1);
        var sold = Sum(t => t == ProductHistoryType.Sold, -1);
        var returned = Sum(t => t == ProductHistoryType.SaleReturned, 1);
        var adjustedIn = inPeriod.Sum(m => m.Change > 0 ? m.Change : 0) - received - returned + Math.Max(0, elsewhere);
        var adjustedOut = inPeriod.Sum(m => m.Change < 0 ? -m.Change : 0) - sold + Math.Max(0, -elsewhere);
        return new ProductStockMovement(opening, received, sold, returned, adjustedIn, adjustedOut, closing);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
