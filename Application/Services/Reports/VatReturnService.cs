using Core.Entities.Purchasing;
using Core.Entities.Sales;
using Core.Enum;
using Core.Vat;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Reports;

/// <summary>What the sales or the purchases of one currency add up to in a VAT return.</summary>
/// <param name="Standard">Standard-rated amounts before VAT.</param>
/// <param name="ZeroRated">Zero-rated amounts (no VAT, but counted in the return).</param>
/// <param name="Exempt">Exempt amounts (outside the return, shown for completeness).</param>
/// <param name="Vat">The VAT: collected on sales (output), paid on purchases (input).</param>
/// <param name="Total">What the documents add up to, VAT included.</param>
public sealed record VatCurrencyTotal(int CurrencyId, string Code, string Notation, int Count, decimal Standard, decimal ZeroRated, decimal Exempt, decimal Vat, decimal Total);

/// <summary>What a document is in a VAT return. <see cref="Return"/> is a credit note: its figures are negative (they lower the sales).</summary>
public enum VatDocumentKind { Sale, Purchase, Expense, Return }

/// <summary>One sale, return, purchase or expense in a VAT return, for the accountant's list.</summary>
/// <param name="Reference">For a return: the number of the receipt it was made against.</param>
/// <param name="VatLbp">The VAT in Lebanese pounds as saved with the document; null when the shop had no LBP currency then.</param>
/// <param name="LbpRate">Lebanese pounds for one unit of the document's currency on its day (a return uses its sale's); null when unknown.</param>
public sealed record VatDocument(
    DateTime DateUtc, VatDocumentKind Kind, string Number, string? Counterparty, string? CounterpartyVatNumber, string? Reference,
    string CurrencyCode, decimal Standard, decimal ZeroRated, decimal Exempt, decimal Vat, decimal Total, decimal? VatLbp, decimal? LbpRate = null)
{
    public bool IsSale => Kind == VatDocumentKind.Sale;
}

/// <summary>
/// The Ministry of Finance's periodic VAT declaration (form ق1-2), part one, in whole Lebanese pounds. Column 1 is the amount before VAT,
/// column 2 the VAT due on sales, column 3 the VAT deductible on purchases. Each document is converted at its own day's rate
/// (<c>LbpRate</c>, or the rate its saved LBP VAT implies). Boxes the app has nothing for (110, 120, 150-180, 220-240) are left empty.
/// </summary>
/// <param name="Box100Amount">Net taxable revenue: standard-rated sales less returns, before VAT.</param>
/// <param name="Box100Vat">VAT due on them: the period's output VAT.</param>
/// <param name="Box130Amount">Net revenue exempt with the right to deduct: zero-rated sales (exports and the like) less returns.</param>
/// <param name="Box140Amount">Net revenue exempt without the right to deduct: exempt sales less returns.</param>
/// <param name="Box200Amount">Net purchases of goods and services, taxable or not, before VAT (every purchase received in the period).</param>
/// <param name="Box200Vat">VAT paid on them that can be deducted.</param>
/// <param name="Box210Amount">Net expenses, taxable or not, before VAT (every expense recorded in the period).</param>
/// <param name="Box210Vat">VAT paid on them that can be deducted.</param>
/// <param name="AtTodaysRate">Documents that saved no rate of their day: converted at today's rate.</param>
/// <param name="WithoutLbp">Documents left out of the amounts: no rate of their day and no LBP currency now.</param>
public sealed record VatForm(
    decimal Box100Amount, decimal Box100Vat, decimal Box130Amount, decimal Box140Amount,
    decimal Box200Amount, decimal Box200Vat, decimal Box210Amount, decimal Box210Vat,
    int AtTodaysRate, int WithoutLbp)
{
    /// <summary>Total of boxes 100 to 180, column 1.</summary>
    public decimal Box190Amount => Box100Amount + Box130Amount + Box140Amount;

    /// <summary>Total of boxes 100 to 180, column 2: the VAT due for the period.</summary>
    public decimal Box190Vat => Box100Vat;

    /// <summary>Total of boxes 200 to 240, column 1.</summary>
    public decimal Box250Amount => Box200Amount + Box210Amount;

    /// <summary>Total of boxes 200 to 240, column 3: the VAT deductible for the period.</summary>
    public decimal Box250Vat => Box200Vat + Box210Vat;

    /// <summary>The tax calculation (boxes 300 to 350) given the credit carried over from the previous period.</summary>
    public VatFormResult Result(decimal carriedInLbp) => new(Box190Vat, carriedInLbp, Box250Vat);
}

/// <summary>Boxes 300 to 350 of the declaration: 340 = 300 - 310 - 330 when positive; otherwise its size goes in 350 and is carried over.</summary>
/// <param name="Box300">VAT due (box 190, column 2).</param>
/// <param name="Box310">Less: the credit carried over from the previous period (its box 350).</param>
/// <param name="Box330">Less: the VAT deductible for this period (box 250, column 3).</param>
public sealed record VatFormResult(decimal Box300, decimal Box310, decimal Box330)
{
    public decimal Net => Box300 - Box310 - Box330;

    /// <summary>Net VAT to pay.</summary>
    public decimal Box340 => Net > 0 ? Net : 0;

    /// <summary>Credit carried over to the next period (refundable on request).</summary>
    public decimal Box350 => Net < 0 ? -Net : 0;
}

/// <summary>
/// A VAT return for a period: VAT collected on sales (output) minus VAT paid on purchases and expenses (input). The LBP figures add up
/// what each document saved at its own day's rate (the owner's choice), so a later rate never changes a past return.
/// </summary>
/// <param name="Returns">Credit notes made in the period (dated the day of the return, whatever the sale's day), negative figures.</param>
/// <param name="SalesVatLbp">VAT collected on the period's sales.</param>
/// <param name="ReturnsVatLbp">VAT given back on the period's returns, negative.</param>
/// <param name="SalesMissingLbp">Sales with VAT but no LBP figure (no LBP currency at the time): left out of <see cref="OutputVatLbp"/>.</param>
/// <param name="InputVatLbp">VAT paid on purchases and on expenses.</param>
/// <param name="PurchasesMissingLbp">Purchases and expenses with VAT but no LBP figure.</param>
/// <param name="PurchasesWithoutSupplierVatNumber">Purchases and expenses with VAT but no VAT number of the supplier or payee: the VAT may not be reclaimable.</param>
public sealed record VatReturn(
    IReadOnlyList<VatCurrencyTotal> Sales,
    IReadOnlyList<VatCurrencyTotal> Returns,
    IReadOnlyList<VatCurrencyTotal> Purchases,
    IReadOnlyList<VatCurrencyTotal> Expenses,
    decimal SalesVatLbp,
    decimal ReturnsVatLbp,
    decimal InputVatLbp,
    int SalesMissingLbp,
    int PurchasesMissingLbp,
    int PurchasesWithoutSupplierVatNumber,
    IReadOnlyList<VatDocument> Documents,
    VatForm Form)
{
    /// <summary>VAT on sales less VAT given back on returns.</summary>
    public decimal OutputVatLbp => SalesVatLbp + ReturnsVatLbp;

    /// <summary>What the shop owes the state for the period (negative: VAT to carry forward or claim back).</summary>
    public decimal VatDueLbp => OutputVatLbp - InputVatLbp;
}

public interface IVatReturnService
{
    /// <summary>The VAT return of the UTC instants <paramref name="fromUtc"/> to <paramref name="toUtc"/> (both inclusive).</summary>
    Task<VatReturn> BuildAsync(DateTime fromUtc, DateTime toUtc);
}

/// <summary>
/// Reads what the checkout and the purchases stored (each line's VAT treatment and the document's VAT) and splits every document into
/// standard / zero-rated / exempt with the same discount sharing the checkout used. Void sales and cancelled purchases are left out:
/// they were reversed.
/// </summary>
public sealed class VatReturnService(ErpDbContext db) : IVatReturnService
{
    public async Task<VatReturn> BuildAsync(DateTime fromUtc, DateTime toUtc)
    {
        var receipts = await db.Set<Receipt>().AsNoTracking()
            .Include(r => r.ReceiptItems).Include(r => r.Currency).Include(r => r.Customer)
            .Where(r => r.TaxIncluded && !r.IsVoid && !r.IsDeleted && r.ReceiptDate >= fromUtc && r.ReceiptDate <= toUtc)
            .OrderBy(r => r.ReceiptDate)
            .ToListAsync();

        var purchases = await db.Purchases.AsNoTracking()
            .Include(p => p.Items).Include(p => p.Currency).Include(p => p.Supplier)
            .Where(p => p.VatMode != PurchaseVatMode.None && p.Status == PurchaseStatus.Received && p.PurchaseDate >= fromUtc && p.PurchaseDate <= toUtc)
            .OrderBy(p => p.PurchaseDate)
            .ToListAsync();

        // Expenses count only when their bill carried VAT; cancelled ones were entered by mistake.
        var expenses = await db.Expenses.AsNoTracking()
            .Include(e => e.Currency)
            .Where(e => e.VatAmount != 0 && e.Status == Core.Entities.Finance.ExpenseStatus.Recorded && e.ExpenseDate >= fromUtc && e.ExpenseDate <= toUtc)
            .OrderBy(e => e.ExpenseDate)
            .ToListAsync();

        // Returns count on the day they were made: a return of a sale from a filed period lowers this period, never the filed one.
        var returns = await db.CreditNotes.AsNoTracking()
            .Include(n => n.Items).Include(n => n.Currency).Include(n => n.Receipt).Include(n => n.Customer)
            .Where(n => n.Receipt.TaxIncluded && n.CreditDate >= fromUtc && n.CreditDate <= toUtc)
            .OrderBy(n => n.CreditDate)
            .ToListAsync();

        var documents = receipts.Select(SaleOf).Concat(returns.Select(ReturnOf)).Concat(purchases.Select(PurchaseOf)).Concat(expenses.Select(ExpenseOf))
            .OrderBy(d => d.DateUtc).ToList();

        // The form's purchases and expenses (boxes 200 and 210) are all of them, taxable or not; the list above is only those with VAT.
        var allPurchases = await db.Purchases.AsNoTracking()
            .Where(p => p.Status == PurchaseStatus.Received && p.PurchaseDate >= fromUtc && p.PurchaseDate <= toUtc)
            .Select(p => new { p.CurrencyId, p.Total, p.VatAmount, p.VatAmountLbp, p.LbpRate })
            .ToListAsync();
        var allExpenses = await db.Expenses.AsNoTracking()
            .Where(e => e.Status == Core.Entities.Finance.ExpenseStatus.Recorded && e.ExpenseDate >= fromUtc && e.ExpenseDate <= toUtc)
            .Select(e => new { e.CurrencyId, e.Amount, e.VatAmount, e.VatAmountLbp, e.LbpRate })
            .ToListAsync();

        var toLbp = new LbpOfDay(await db.Currencies.AsNoTracking().ToListAsync());
        var sides = documents.Where(d => d.Kind is VatDocumentKind.Sale or VatDocumentKind.Return)
            .Select(d => (Document: d, Rate: toLbp.Rate(d.LbpRate, d.Vat, d.VatLbp, d.CurrencyCode) ?? 0)).ToList();
        decimal SalesPart(Func<VatDocument, decimal> part) => Whole(sides.Sum(s => part(s.Document) * s.Rate));
        var form = new VatForm(
            SalesPart(d => d.Standard),
            receipts.Sum(r => r.TaxAmountLbp ?? 0) - returns.Sum(n => n.TaxAmountLbp ?? 0),
            SalesPart(d => d.ZeroRated),
            SalesPart(d => d.Exempt),
            Whole(allPurchases.Sum(p => (p.Total - p.VatAmount) * (toLbp.Rate(p.LbpRate, p.VatAmount, p.VatAmountLbp, p.CurrencyId) ?? 0))),
            purchases.Sum(p => p.VatAmountLbp ?? 0),
            Whole(allExpenses.Sum(e => (e.Amount - e.VatAmount) * (toLbp.Rate(e.LbpRate, e.VatAmount, e.VatAmountLbp, e.CurrencyId) ?? 0))),
            expenses.Sum(e => e.VatAmountLbp ?? 0),
            toLbp.AtTodaysRate,
            toLbp.Without);

        return new VatReturn(
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Sale), receipts.ToDictionary(r => r.ReceiptNumber, r => r.Currency)),
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Return), returns.ToDictionary(n => n.Number, n => n.Currency)),
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Purchase), purchases.ToDictionary(p => p.Number, p => p.Currency)),
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Expense), expenses.ToDictionary(e => e.Number, e => e.Currency)),
            receipts.Sum(r => r.TaxAmountLbp ?? 0),
            -returns.Sum(n => n.TaxAmountLbp ?? 0),
            purchases.Sum(p => p.VatAmountLbp ?? 0) + expenses.Sum(e => e.VatAmountLbp ?? 0),
            receipts.Count(r => r.TaxAmount != 0 && r.TaxAmountLbp is null) + returns.Count(n => n.TaxAmount != 0 && n.TaxAmountLbp is null),
            purchases.Count(p => p.VatAmount != 0 && p.VatAmountLbp is null) + expenses.Count(e => e.VatAmountLbp is null),
            purchases.Count(p => p.VatAmount != 0 && string.IsNullOrWhiteSpace(p.Supplier.VatNumber)) + expenses.Count(e => string.IsNullOrWhiteSpace(e.PayeeVatNumber)),
            documents,
            form);
    }

    private static decimal Whole(decimal lbp) => Math.Round(lbp, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// A document's Lebanese pounds per unit of its currency on its own day: the rate it saved, else the one its saved LBP VAT implies
    /// (documents from before rates were saved), else 1 for LBP itself, else today's rate (counted in <see cref="AtTodaysRate"/>).
    /// Call once per document: the counts are per call.
    /// </summary>
    private sealed class LbpOfDay(List<Currency> currencies)
    {
        private readonly Currency? lbp = currencies.FirstOrDefault(c => c.Code == "LBP" && c.IsActive);

        public int AtTodaysRate { get; private set; }
        public int Without { get; private set; }

        public decimal? Rate(decimal? savedRate, decimal vat, decimal? vatLbp, int currencyId)
            => Rate(savedRate, vat, vatLbp, currencies.FirstOrDefault(c => c.Id == currencyId));

        public decimal? Rate(decimal? savedRate, decimal vat, decimal? vatLbp, string currencyCode)
            => Rate(savedRate, vat, vatLbp, currencies.FirstOrDefault(c => c.Code == currencyCode));

        private decimal? Rate(decimal? savedRate, decimal vat, decimal? vatLbp, Currency? currency)
        {
            if (savedRate is { } rate) return rate;
            if (vat != 0 && vatLbp is { } l) return l / vat;
            if (currency?.Code == "LBP") return 1;
            if (currency is not null && lbp is not null)
            {
                AtTodaysRate++;
                return Application.Services.Products.PriceRules.ConvertViaUsd(1m, currency, lbp);
            }
            Without++;
            return null;
        }
    }

    /// <summary>
    /// A sale's split: the receipt's discount and any cash rounding are shared over its lines (as at checkout), so each line's part
    /// is what was really paid for it; the standard part before VAT is what the standard lines were paid minus the receipt's VAT.
    /// </summary>
    private static VatDocument SaleOf(Receipt r)
    {
        var items = r.ReceiptItems.Where(i => !i.IsDeleted).OrderBy(i => i.Id).ToList();
        var lines = items.Select(i => new VatLineInput(i.LineTotal, i.VatTreatment ?? VatTreatment.Standard)).ToList();
        var shares = VatMath.ShareDiscount(lines, lines.Sum(l => l.Gross) - r.TotalAmount);
        decimal Paid(VatTreatment t) => lines.Select((l, i) => l.Treatment == t ? l.Gross - shares[i] : 0).Sum();

        var customer = !string.IsNullOrWhiteSpace(r.CustomerName) ? r.CustomerName : r.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : null;
        return new VatDocument(r.ReceiptDate, VatDocumentKind.Sale, r.ReceiptNumber, string.IsNullOrWhiteSpace(customer) ? null : customer, null, null,
            r.Currency?.Code ?? "", Paid(VatTreatment.Standard) - r.TaxAmount, Paid(VatTreatment.ZeroRated), Paid(VatTreatment.Exempt),
            r.TaxAmount, r.TotalAmount, r.TaxAmountLbp, r.LbpRate);
    }

    /// <summary>A return's split, negative: each returned line's amount by its treatment, the note's VAT taken out of the standard part.</summary>
    private static VatDocument ReturnOf(CreditNote n)
    {
        decimal Back(VatTreatment t) => n.Items.Where(i => (i.VatTreatment ?? VatTreatment.Standard) == t).Sum(i => i.Amount);
        var customer = n.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : null;
        return new VatDocument(n.CreditDate, VatDocumentKind.Return, n.Number, string.IsNullOrWhiteSpace(customer) ? null : customer, null,
            n.Receipt.ReceiptNumber, n.Currency?.Code ?? "", -(Back(VatTreatment.Standard) - n.TaxAmount), -Back(VatTreatment.ZeroRated),
            -Back(VatTreatment.Exempt), -n.TaxAmount, -n.Total, n.TaxAmountLbp is { } lbp ? -lbp : null,
            n.Receipt.LbpRate ?? (n.Receipt.TaxAmount != 0 && n.Receipt.TaxAmountLbp is { } saleLbp ? saleLbp / n.Receipt.TaxAmount : null));
    }

    /// <summary>A purchase's split: the discount shared over its lines; VAT inside the costs is taken out of the standard part.</summary>
    private static VatDocument PurchaseOf(Purchase p)
    {
        var items = p.Items.OrderBy(i => i.Id).ToList();
        var lines = items.Select(i => new VatLineInput(i.LineTotal, i.VatTreatment ?? VatTreatment.Standard)).ToList();
        var shares = VatMath.ShareDiscount(lines, p.DiscountAmount);
        decimal Net(VatTreatment t) => lines.Select((l, i) => l.Treatment == t ? l.Gross - shares[i] : 0).Sum();

        var standard = Net(VatTreatment.Standard) - (p.VatMode == PurchaseVatMode.Included ? p.VatAmount : 0);
        return new VatDocument(p.PurchaseDate, VatDocumentKind.Purchase, p.Number, p.Supplier.Name,
            string.IsNullOrWhiteSpace(p.Supplier.VatNumber) ? null : p.Supplier.VatNumber, p.SupplierReference,
            p.Currency?.Code ?? "", standard, Net(VatTreatment.ZeroRated), Net(VatTreatment.Exempt), p.VatAmount, p.Total, p.VatAmountLbp, p.LbpRate);
    }

    /// <summary>An expense's bill: all of it standard-rated (its VAT says so), the VAT inside the amount.</summary>
    private static VatDocument ExpenseOf(Core.Entities.Finance.Expense e)
        => new(e.ExpenseDate, VatDocumentKind.Expense, e.Number, e.Payee ?? e.Category, e.PayeeVatNumber, e.Reference,
            e.Currency?.Code ?? "", e.Amount - e.VatAmount, 0, 0, e.VatAmount, e.Amount, e.VatAmountLbp, e.LbpRate);

    private static List<VatCurrencyTotal> Totals(IEnumerable<VatDocument> documents, Dictionary<string, Currency> currencyOf)
        => documents
            .GroupBy(d => currencyOf[d.Number]?.Id ?? 0)
            .Select(g =>
            {
                var currency = currencyOf[g.First().Number];
                return new VatCurrencyTotal(g.Key, currency?.Code ?? "", currency?.Notation ?? "", g.Count(),
                    g.Sum(d => d.Standard), g.Sum(d => d.ZeroRated), g.Sum(d => d.Exempt), g.Sum(d => d.Vat), g.Sum(d => d.Total));
            })
            .OrderBy(t => t.Code, StringComparer.Ordinal)
            .ToList();
}
