using Application.IServices.Base;
using Application.IServices.Products;
using Application.Services.Vat;
using Core.Auditing;
using Core.Entities.Products;
using Core.Entities.Sales;
using Core.Entities.Users;
using Core.Enum;
using Core.ICache;
using Core.IRepositories.Products;
using Core.Vat;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Sales;

/// <param name="Quantity">In the line's own measure: pieces, or the weight/volume of a product sold by weight.</param>
/// <param name="Restock">Put the units back on the shelf (false: damaged, thrown away).</param>
public sealed record NewCreditNoteLine(int ReceiptItemId, decimal Quantity, bool Restock);

public sealed record NewCreditNote(int ReceiptId, IReadOnlyList<NewCreditNoteLine> Lines, CreditRefundMethod RefundMethod, string? Reason);

/// <summary>What is left to return on one receipt line.</summary>
/// <param name="ByMeasure">Sold by weight or volume: <paramref name="Sold"/> and the quantities are that measure, not pieces.</param>
/// <param name="Paid">What the customer really paid for the line (its share of the receipt's discount taken off), VAT included.</param>
/// <param name="AmountLeft">What returning all that is left would give back.</param>
public sealed record ReturnableLine(
    int ReceiptItemId, int ProductId, string ProductName, string? Unit, bool ByMeasure,
    decimal Sold, decimal Returned, decimal Left, decimal Paid, decimal AmountLeft);

/// <summary>A receipt seen for a return: its lines and the credit notes already made against it.</summary>
/// <param name="Blocker">Why nothing can be returned (<c>receipt_void</c>, <c>nothing_left</c>), or null.</param>
/// <param name="FiledThrough">The last filed day when the sale is inside a filed VAT period (it can then only be returned, not voided).</param>
public sealed record ReceiptReturns(int ReceiptId, string ReceiptNumber, DateTime ReceiptDate, bool IsVoid, int? CustomerId, string CurrencyCode,
    string CurrencyNotation, string? Blocker, DateTime? FiledThrough, IReadOnlyList<ReturnableLine> Lines, IReadOnlyList<CreditNote> CreditNotes);

public sealed class CreditNoteFilter
{
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public string? Search { get; init; }
}

/// <summary>A broken rule of a return; <see cref="Code"/> goes to the API as is.</summary>
public sealed class CreditNoteRuleException(string code, string message) : Exception(message)
{
    public const string ReceiptNotFound = "receipt_not_found";
    public const string ReceiptVoid = "receipt_void";
    public const string NoLines = "no_lines";
    public const string UnknownLine = "unknown_line";
    public const string BadQuantity = "bad_quantity";
    public const string TooMany = "quantity_exceeds_left";
    public const string ReasonRequired = "reason_required";
    public const string AccountNeedsCustomer = "account_needs_customer";
    public const string DrawerNotOpen = "drawer_not_open";
    public const string NoWhishWallet = "no_whish_wallet";
    public const string HasReturns = "sale_has_returns";

    public string Code { get; } = code;
}

public interface ICreditNoteService
{
    /// <summary>The receipt's lines with what is left to return, and its credit notes; null when the receipt does not exist.</summary>
    Task<ReceiptReturns?> ForReceiptAsync(int receiptId);

    /// <summary>
    /// What stops these sales from being voided, for a list: the last filed VAT day (a receipt on or before it is locked) and the orders
    /// that already have a return. The same rules the void itself enforces.
    /// </summary>
    Task<VoidLocks> VoidLocksAsync(IReadOnlyCollection<int> orderIds);

    /// <summary>Every line given back on returns made between the two UTC instants (inclusive), for the sales figures; amounts in the main currency.</summary>
    Task<IReadOnlyList<ReturnedLine>> ReturnedLinesAsync(DateTime fromUtc, DateTime toUtc);

    /// <summary>
    /// Makes a return dated now, in one transaction: the credit note, the units back on the shelf (lines marked restock), and the money
    /// back by <see cref="NewCreditNote.RefundMethod"/>. Throws <see cref="CreditNoteRuleException"/> on a broken rule.
    /// </summary>
    Task<CreditNote> CreateAsync(NewCreditNote request, int userId);

    Task<CreditNote?> GetAsync(int id);

    Task<(List<CreditNote> Rows, int Total)> SearchAsync(CreditNoteFilter filter, int skip, int take);
}

/// <summary>
/// Returns against sales. Each receipt line is worth what the customer really paid for it (the receipt's discount and cash rounding
/// shared over its lines exactly as the VAT return shares them), and a return gives back the same share of that and of its VAT, so
/// returning a whole receipt in any number of steps gives back exactly what it took, to the cent.
/// </summary>
/// <summary>
/// One line of a return, for the sales figures: what went back (VAT included, converted into the main currency like the sales figures), how
/// much of it (pieces, or the weight or volume when <paramref name="ByMeasure"/>), and what it cost (main currency too).
/// </summary>
/// <param name="CreditDateUtc">When the return was made: it counts on that day, not on the day of the sale.</param>
/// <param name="Cost">The cost of the units that came back, from the sale; null when the sale had none.</param>
/// <param name="Restocked">The units went back on the shelf; false when they were thrown away.</param>
public sealed record ReturnedLine(
    DateTime CreditDateUtc, int ProductId, string ProductName, int? CategoryId, decimal Quantity, bool ByMeasure, decimal Amount, decimal? Cost, bool Restocked)
{
    /// <summary>
    /// The profit the sale made on these units, which the return takes back: the refund less the cost when the units are on the shelf again,
    /// the whole refund when they were thrown away. Null when the cost is unknown (the sales figures leave such lines out of the profit).
    /// </summary>
    public decimal? ProfitTakenBack => Cost is { } cost ? Amount - (Restocked ? cost : 0) : null;
}

/// <summary>See <see cref="ICreditNoteService.VoidLocksAsync"/>.</summary>
public sealed record VoidLocks(DateTime? FiledThrough, IReadOnlySet<int> OrdersWithReturns)
{
    /// <summary><c>period_filed</c>, <c>sale_has_returns</c> or null, for a live receipt of <paramref name="orderId"/> made at <paramref name="receiptUtc"/>.</summary>
    public string? BlockerFor(int orderId, DateTime receiptUtc)
        => FiledPeriod.Covers(FiledThrough, receiptUtc) ? FiledPeriodException.Code
            : OrdersWithReturns.Contains(orderId) ? CreditNoteRuleException.HasReturns
            : null;
}

public sealed class CreditNoteService(
    ErpDbContext db,
    IProductRepository products,
    IProductHistoryService history,
    ICurrencyConversionService conversion,
    ICacheService cache,
    IAuditTrail audit) : ICreditNoteService
{
    private const int MoneyDecimals = 2;

    /// <summary>One receipt line with what it is worth, and what earlier returns already took.</summary>
    private sealed record LineWorth(ReceiptItem Item, decimal Measure, decimal Paid, decimal Vat, decimal Returned, decimal ReturnedAmount, decimal ReturnedVat)
    {
        public decimal Left => Measure - Returned;
    }

    public async Task<VoidLocks> VoidLocksAsync(IReadOnlyCollection<int> orderIds)
    {
        var through = await FiledPeriod.ThroughAsync(db);
        if (orderIds.Count == 0) return new VoidLocks(through, new HashSet<int>());
        var returned = await db.CreditNotes.AsNoTracking().Where(n => orderIds.Contains(n.OrderId)).Select(n => n.OrderId).Distinct().ToListAsync();
        return new VoidLocks(through, returned.ToHashSet());
    }

    public async Task<IReadOnlyList<ReturnedLine>> ReturnedLinesAsync(DateTime fromUtc, DateTime toUtc)
    {
        var rows = await db.CreditNoteItems.AsNoTracking()
            .Where(i => i.CreditNote.CreditDate >= fromUtc && i.CreditNote.CreditDate <= toUtc)
            .Select(i => new
            {
                i.CreditNote.CreditDate,
                i.CreditNote.CurrencyId,
                i.ProductId,
                i.ProductName,
                CategoryId = db.Products.Where(p => p.Id == i.ProductId).Select(p => (int?)p.CategoryId).FirstOrDefault(),
                i.Quantity,
                ByMeasure = i.ReceiptItem.WeightOrVolume != null,
                i.Amount,
                i.Cost,
                i.Restocked,
            })
            .ToListAsync();
        if (rows.Count == 0) return [];

        // Same conversion as the sales figures and the profit and loss: through USD at today's rates, into the default currency.
        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).First();
        var byId = currencies.ToDictionary(c => c.Id);
        decimal ToMain(decimal amount, int currencyId)
            => byId.TryGetValue(currencyId, out var from) && from.RateToUSD > 0 ? Application.Services.Products.PriceRules.ConvertViaUsd(amount, from, main) : amount;

        return rows.Select(r => new ReturnedLine(
            r.CreditDate, r.ProductId, r.ProductName, r.CategoryId, r.Quantity, r.ByMeasure,
            ToMain(r.Amount, r.CurrencyId), r.Cost is { } cost ? ToMain(cost, r.CurrencyId) : null, r.Restocked)).ToList();
    }

    public async Task<ReceiptReturns?> ForReceiptAsync(int receiptId)
    {
        var receipt = await db.Receipts.AsNoTracking().Include(r => r.ReceiptItems).Include(r => r.Currency)
            .FirstOrDefaultAsync(r => r.Id == receiptId && !r.IsDeleted);
        if (receipt is null) return null;

        var notes = await NotesOf(receiptId);
        var worth = Worth(receipt, notes);
        var lines = worth.Select(w => new ReturnableLine(
            w.Item.Id, w.Item.ProductId, w.Item.ProductName, w.Item.Unit, w.Item.WeightOrVolume is > 0,
            w.Measure, w.Returned, w.Left, Round(w.Paid), Round(w.Paid - w.ReturnedAmount))).ToList();

        var blocker = receipt.IsVoid ? CreditNoteRuleException.ReceiptVoid
            : lines.All(l => l.Left <= 0) ? "nothing_left"
            : null;
        var through = await FiledPeriod.ThroughAsync(db);
        return new ReceiptReturns(receipt.Id, receipt.ReceiptNumber, receipt.ReceiptDate, receipt.IsVoid, receipt.CustomerId,
            receipt.Currency?.Code ?? "", receipt.Currency?.Notation ?? "", blocker, FiledPeriod.Covers(through, receipt.ReceiptDate) ? through : null, lines, notes);
    }

    public async Task<CreditNote> CreateAsync(NewCreditNote request, int userId)
    {
        var reason = Clean(request.Reason, 500) ?? throw new CreditNoteRuleException(CreditNoteRuleException.ReasonRequired, "Say why the items came back.");
        var wanted = request.Lines.Where(l => l.Quantity != 0).ToList();
        if (wanted.Count == 0)
            throw new CreditNoteRuleException(CreditNoteRuleException.NoLines, "Pick at least one item to return.");
        if (wanted.Any(l => l.Quantity < 0) || wanted.GroupBy(l => l.ReceiptItemId).Any(g => g.Count() > 1))
            throw new CreditNoteRuleException(CreditNoteRuleException.BadQuantity, "Quantities must be above zero, one per line.");

        // A return is dated now: it never touches a filed period unless the filing reaches today.
        await FiledPeriod.EnsureOpenAsync(db, DateTime.UtcNow, "A return");

        CreditNote? note = null;
        var restocked = 0;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            restocked = 0;
            await using var transaction = await db.Database.BeginTransactionAsync();

            var receipt = await db.Receipts.Include(r => r.ReceiptItems)
                .FirstOrDefaultAsync(r => r.Id == request.ReceiptId && !r.IsDeleted)
                ?? throw new CreditNoteRuleException(CreditNoteRuleException.ReceiptNotFound, "That receipt does not exist.");
            if (receipt.IsVoid)
                throw new CreditNoteRuleException(CreditNoteRuleException.ReceiptVoid, "That receipt is void: nothing is left to return.");

            var earlier = await NotesOf(receipt.Id);
            var worth = Worth(receipt, earlier).ToDictionary(w => w.Item.Id);

            note = new CreditNote
            {
                ReceiptId = receipt.Id,
                OrderId = receipt.OrderId,
                CustomerId = receipt.CustomerId,
                CreditDate = DateTime.UtcNow,
                CurrencyId = receipt.CurrencyId,
                RefundMethod = request.RefundMethod,
                Reason = reason,
                UserId = userId,
            };

            decimal vatUnrounded = 0;
            foreach (var line in wanted)
            {
                if (!worth.TryGetValue(line.ReceiptItemId, out var w))
                    throw new CreditNoteRuleException(CreditNoteRuleException.UnknownLine, "That item is not on the receipt.");
                if (line.Quantity > w.Left)
                    throw new CreditNoteRuleException(CreditNoteRuleException.TooMany, $"Only {w.Left:0.###} of {w.Item.ProductName} is left to return.");

                // Everything that is left: exactly what is left, so the returns of a line add up to what was paid for it.
                var all = line.Quantity == w.Left;
                var share = line.Quantity / w.Measure;
                var amount = all ? w.Paid - w.ReturnedAmount : Round(w.Paid * share);
                var vat = all ? w.Vat - w.ReturnedVat : w.Vat * share;
                vatUnrounded += vat;

                note.Items.Add(new CreditNoteItem
                {
                    ReceiptItemId = w.Item.Id,
                    ProductId = w.Item.ProductId,
                    ProductName = w.Item.ProductName,
                    Quantity = line.Quantity,
                    Amount = Round(amount),
                    VatTreatment = w.Item.VatTreatment,
                    TaxRate = receipt.TaxIncluded ? w.Item.TaxRate : 0,
                    TaxAmount = Round(vat),
                    Cost = w.Item.UnitCost is { } unitCost ? Math.Round(unitCost * w.Item.Quantity * share, 4) : null,
                    Restocked = line.Restock,
                });
            }

            note.Total = note.Items.Sum(i => i.Amount);
            // The whole receipt is now back: what is left of its VAT, so all its returns give back exactly the VAT it declared.
            var everythingBack = worth.Values.All(w => w.Left == (wanted.FirstOrDefault(l => l.ReceiptItemId == w.Item.Id)?.Quantity ?? 0));
            note.TaxAmount = !receipt.TaxIncluded ? 0
                : everythingBack ? receipt.TaxAmount - earlier.Sum(n => n.TaxAmount)
                : Round(vatUnrounded);
            if (receipt.TaxAmountLbp is { } lbp && receipt.TaxAmount != 0 && note.TaxAmount != 0)
                note.TaxAmountLbp = everythingBack
                    ? lbp - earlier.Sum(n => n.TaxAmountLbp ?? 0)
                    : Math.Round(lbp * note.TaxAmount / receipt.TaxAmount, 0, MidpointRounding.AwayFromZero);

            await PayBackAsync(note, receipt, userId);

            db.CreditNotes.Add(note);
            await db.SaveChangesAsync();
            var number = note.Number;

            // The money movements were saved before the note had a number: name them now.
            if (note.CashDropId is { } dropId && await db.Set<CashDrop>().FindAsync(dropId) is { } drop) drop.Reason = $"Refund {number}";
            if (note.WalletTransactionId is { } rowId && await db.WalletTransactions.FindAsync(rowId) is { } row) row.Notes = $"Refund {number} on receipt {receipt.ReceiptNumber}";
            if (note.CustomerDebtTransactionId is { } debtId && await db.CustomerDebtTransactions.FindAsync(debtId) is { } debt)
                debt.Note = $"Return {number} (receipt {receipt.ReceiptNumber}): {reason}";

            foreach (var item in note.Items.Where(i => i.Restocked))
            {
                if (await products.RestoreStockAsync(item.ProductId, item.Quantity))
                {
                    restocked++;
                    await history.RecordMovementAsync(item.ProductId, ProductHistoryType.SaleReturned, item.Quantity, orderId: receipt.OrderId,
                        reason: $"Return {number}: {reason}");
                }
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        if (restocked > 0)
            await cache.ClearPOSCachesAsync();

        audit.LogBusiness(AuditActions.CreditNoteCreated,
            $"Return {note!.Number} on receipt {request.ReceiptId}: {note.Total:0.##} back by {note.RefundMethod}, {note.Items.Count} line(s), {restocked} restocked",
            nameof(CreditNote), entityId: note.Id, entityLabel: note.Number,
            details: new { note.Id, note.ReceiptId, note.Total, note.TaxAmount, note.TaxAmountLbp, refund = note.RefundMethod.ToString(), reason, lines = note.Items.Select(i => new { i.ReceiptItemId, i.Quantity, i.Amount, i.Restocked }) });

        return (await GetAsync(note.Id))!;
    }

    /// <summary>Moves the money back before the note is saved (ids only), so a refund that cannot happen saves nothing.</summary>
    private async Task PayBackAsync(CreditNote note, Receipt receipt, int userId)
    {
        switch (note.RefundMethod)
        {
            case CreditRefundMethod.Cash:
            {
                var drawer = await db.Set<CashDrawerSession>().AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId && s.IsOpen && !s.IsDeleted)
                    ?? throw new CreditNoteRuleException(CreditNoteRuleException.DrawerNotOpen, "Open your cash drawer first to refund cash from it.");
                // The drop is worth so much in the shop's main currency, and takes the notes the sale was made in.
                var mainCurrencyId = await conversion.GetSystemDefaultCurrencyIdAsync();
                var inMain = Math.Round(await conversion.ConvertAmountAsync(note.Total, note.CurrencyId, mainCurrencyId), MoneyDecimals);
                var drop = await new CashDrop(drawer.Id, userId, inMain, "Refund", $"Return on receipt {receipt.ReceiptNumber}").TakenInAsync(db, note.CurrencyId, note.Total);
                db.Set<CashDrop>().Add(drop);
                await db.SaveChangesAsync();
                note.CashDropId = drop.Id;
                break;
            }
            case CreditRefundMethod.Account:
            {
                if (receipt.CustomerId is not { } customerId || customerId <= 0)
                    throw new CreditNoteRuleException(CreditNoteRuleException.AccountNeedsCustomer, "A walk-in sale has no account to credit: refund it another way.");
                var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId)
                    ?? throw new CreditNoteRuleException(CreditNoteRuleException.AccountNeedsCustomer, "The sale's customer no longer exists.");
                // The balance is in the main currency. A return of a sale made on account goes back at that sale's own rate, so returning
                // all of it clears exactly what it added; any other sale in another currency goes back at today's rate.
                var money = new DrawerMoney(await db.Currencies.AsNoTracking().ToListAsync());
                var otherCurrency = money.IdOrMain(note.CurrencyId) != money.MainId;
                var credit = money.ToMain(note.Total, note.CurrencyId);
                if (otherCurrency)
                {
                    var sale = await db.CustomerDebtTransactions.AsNoTracking()
                        .Where(t => t.OrderId == receipt.OrderId && t.Type == CustomerDebtTransactionType.Sale && t.CurrencyAmount != null && t.CurrencyId == note.CurrencyId)
                        .OrderBy(t => t.Id).FirstOrDefaultAsync();
                    if (sale is { CurrencyAmount: { } original } && original != 0)
                        credit = Math.Round(note.Total * sale.Amount / original, MoneyDecimals);
                }
                if (credit <= 0)
                    credit = 0.01m;

                // Not linked to the order: voiding and moving the sale's own debt stay about the sale.
                var entry = new CustomerDebtTransaction(customerId, userId, -credit, CustomerDebtTransactionType.SaleReturn, $"Return on receipt {receipt.ReceiptNumber}")
                {
                    CurrencyId = otherCurrency ? note.CurrencyId : null,
                    CurrencyAmount = otherCurrency ? -note.Total : null,
                };
                db.CustomerDebtTransactions.Add(entry);
                customer.Balance -= credit;
                await db.SaveChangesAsync();
                note.CustomerDebtTransactionId = entry.Id;
                break;
            }
            case CreditRefundMethod.Whish:
            {
                var wallet = await db.Wallets.AsNoTracking().Where(w => w.Provider == WalletProvider.Whish && w.IsActive && !w.IsDeleted).OrderBy(w => w.Id).FirstOrDefaultAsync()
                    ?? throw new CreditNoteRuleException(CreditNoteRuleException.NoWhishWallet, "Set up the shop's Whish wallet first.");
                var row = new WalletTransaction(wallet.Id, WalletTransactionType.Withdrawal, -note.Total, note.CurrencyId, userId, null, $"Refund on receipt {receipt.ReceiptNumber}");
                db.WalletTransactions.Add(row);
                await db.SaveChangesAsync();
                note.WalletTransactionId = row.Id;
                break;
            }
        }
    }

    public async Task<CreditNote?> GetAsync(int id)
        => await db.CreditNotes.AsNoTracking()
            .Include(n => n.Items).ThenInclude(i => i.ReceiptItem)
            .Include(n => n.Currency).Include(n => n.Receipt).Include(n => n.Customer).Include(n => n.User)
            .FirstOrDefaultAsync(n => n.Id == id);

    public async Task<(List<CreditNote> Rows, int Total)> SearchAsync(CreditNoteFilter filter, int skip, int take)
    {
        var query = db.CreditNotes.AsNoTracking().Include(n => n.Currency).Include(n => n.Receipt).Include(n => n.Customer).AsQueryable();
        if (filter.FromUtc is { } from) query = query.Where(n => n.CreditDate >= from);
        if (filter.ToUtc is { } to) query = query.Where(n => n.CreditDate <= to);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var q = filter.Search.Trim().ToLower();
            var number = q.StartsWith("cn-") && int.TryParse(q[3..], out var n) ? n : (int?)null;
            query = query.Where(c => c.Receipt.ReceiptNumber.ToLower().Contains(q) || c.Reason.ToLower().Contains(q)
                || (c.Customer != null && (c.Customer.FirstName + " " + c.Customer.LastName).ToLower().Contains(q))
                || (number != null && c.Id == number));
        }
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(n => n.CreditDate).ThenByDescending(n => n.Id).Skip(skip).Take(take).ToListAsync();
        return (rows, total);
    }

    private async Task<List<CreditNote>> NotesOf(int receiptId)
        => await db.CreditNotes.AsNoTracking().Include(n => n.Items).Include(n => n.Currency)
            .Where(n => n.ReceiptId == receiptId).OrderBy(n => n.Id).ToListAsync();

    /// <summary>
    /// Each line's worth: the receipt's discount and cash rounding shared over its lines as at checkout (<see cref="VatMath.ShareDiscount"/>),
    /// and the VAT inside each line's part (unrounded, so shares of it add up). Earlier returns are added up per line.
    /// </summary>
    private static List<LineWorth> Worth(Receipt receipt, IReadOnlyList<CreditNote> earlier)
    {
        var items = receipt.ReceiptItems.Where(i => !i.IsDeleted).OrderBy(i => i.Id).ToList();
        var lines = items.Select(i => new VatLineInput(i.LineTotal, i.VatTreatment ?? VatTreatment.Standard)).ToList();
        var shares = VatMath.ShareDiscount(lines, lines.Sum(l => l.Gross) - receipt.TotalAmount);
        var before = earlier.SelectMany(n => n.Items).GroupBy(i => i.ReceiptItemId).ToDictionary(g => g.Key, g => g.ToList());

        return items.Select((item, i) =>
        {
            var paid = lines[i].Gross - shares[i];
            var rate = receipt.TaxIncluded ? item.TaxRate : 0;
            var vat = rate == 0 ? 0 : paid * rate / (1 + rate);
            var done = before.GetValueOrDefault(item.Id) ?? [];
            return new LineWorth(item, item.WeightOrVolume is > 0 ? item.WeightOrVolume.Value : item.Quantity, paid, vat,
                done.Sum(d => d.Quantity), done.Sum(d => d.Amount), done.Sum(d => d.TaxAmount));
        }).ToList();
    }

    private static decimal Round(decimal value) => Math.Round(value, MoneyDecimals, MidpointRounding.AwayFromZero);

    private static string? Clean(string? text, int max)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }
}
