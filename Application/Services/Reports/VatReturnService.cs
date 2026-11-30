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

public enum VatDocumentKind { Sale, Purchase, Expense }

/// <summary>One sale, purchase or expense in a VAT return, for the accountant's list.</summary>
/// <param name="VatLbp">The VAT in Lebanese pounds as saved with the document; null when the shop had no LBP currency then.</param>
public sealed record VatDocument(
    DateTime DateUtc, VatDocumentKind Kind, string Number, string? Counterparty, string? CounterpartyVatNumber, string? Reference,
    string CurrencyCode, decimal Standard, decimal ZeroRated, decimal Exempt, decimal Vat, decimal Total, decimal? VatLbp)
{
    public bool IsSale => Kind == VatDocumentKind.Sale;
}

/// <summary>
/// A VAT return for a period: VAT collected on sales (output) minus VAT paid on purchases and expenses (input). The LBP figures add up
/// what each document saved at its own day's rate (the owner's choice), so a later rate never changes a past return.
/// </summary>
/// <param name="SalesMissingLbp">Sales with VAT but no LBP figure (no LBP currency at the time): left out of <see cref="OutputVatLbp"/>.</param>
/// <param name="InputVatLbp">VAT paid on purchases and on expenses.</param>
/// <param name="PurchasesMissingLbp">Purchases and expenses with VAT but no LBP figure.</param>
/// <param name="PurchasesWithoutSupplierVatNumber">Purchases and expenses with VAT but no VAT number of the supplier or payee: the VAT may not be reclaimable.</param>
public sealed record VatReturn(
    IReadOnlyList<VatCurrencyTotal> Sales,
    IReadOnlyList<VatCurrencyTotal> Purchases,
    IReadOnlyList<VatCurrencyTotal> Expenses,
    decimal OutputVatLbp,
    decimal InputVatLbp,
    int SalesMissingLbp,
    int PurchasesMissingLbp,
    int PurchasesWithoutSupplierVatNumber,
    IReadOnlyList<VatDocument> Documents)
{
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

        var documents = receipts.Select(SaleOf).Concat(purchases.Select(PurchaseOf)).Concat(expenses.Select(ExpenseOf)).OrderBy(d => d.DateUtc).ToList();

        return new VatReturn(
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Sale), receipts.ToDictionary(r => r.ReceiptNumber, r => r.Currency)),
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Purchase), purchases.ToDictionary(p => p.Number, p => p.Currency)),
            Totals(documents.Where(d => d.Kind == VatDocumentKind.Expense), expenses.ToDictionary(e => e.Number, e => e.Currency)),
            receipts.Sum(r => r.TaxAmountLbp ?? 0),
            purchases.Sum(p => p.VatAmountLbp ?? 0) + expenses.Sum(e => e.VatAmountLbp ?? 0),
            receipts.Count(r => r.TaxAmount != 0 && r.TaxAmountLbp is null),
            purchases.Count(p => p.VatAmount != 0 && p.VatAmountLbp is null) + expenses.Count(e => e.VatAmountLbp is null),
            purchases.Count(p => p.VatAmount != 0 && string.IsNullOrWhiteSpace(p.Supplier.VatNumber)) + expenses.Count(e => string.IsNullOrWhiteSpace(e.PayeeVatNumber)),
            documents);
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
            r.TaxAmount, r.TotalAmount, r.TaxAmountLbp);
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
            p.Currency?.Code ?? "", standard, Net(VatTreatment.ZeroRated), Net(VatTreatment.Exempt), p.VatAmount, p.Total, p.VatAmountLbp);
    }

    /// <summary>An expense's bill: all of it standard-rated (its VAT says so), the VAT inside the amount.</summary>
    private static VatDocument ExpenseOf(Core.Entities.Finance.Expense e)
        => new(e.ExpenseDate, VatDocumentKind.Expense, e.Number, e.Payee ?? e.Category, e.PayeeVatNumber, e.Reference,
            e.Currency?.Code ?? "", e.Amount - e.VatAmount, 0, 0, e.VatAmount, e.Amount, e.VatAmountLbp);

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
