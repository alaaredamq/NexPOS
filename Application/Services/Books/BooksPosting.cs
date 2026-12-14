using System.Text.RegularExpressions;
using Application.Services.Products;
using Application.Services.Sales;
using Core.Entities.Books;
using Core.Entities.Finance;
using Core.Entities.Products;
using Core.Entities.Purchasing;
using Core.Entities.Sales;
using Core.Enum;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using static Application.Services.Books.ChartOfAccounts;

namespace Application.Services.Books;

public interface IBooksPosting
{
    /// <summary>
    /// Writes the journal entries of every document that has none yet: sales and their voids, returns, purchases, expenses, vouchers,
    /// corrections of what customers and suppliers owe, cash taken out of or put into the drawer, drawer count differences, wallet
    /// movements and donations. Safe to run any time and as often as wanted: each document and event is posted once.
    /// </summary>
    /// <returns>How many entries were added.</returns>
    Task<int> SyncAsync();
}

/// <summary>
/// The books are made from the documents rather than beside them: nothing that sells, buys or moves money needs to know about them, every
/// document from before the books existed is posted the first time they are opened, and the journal can never disagree with the receipts.
/// Amounts are in the shop's main currency, each document converted at the rate of its own day; the pound columns use that day's rate.
/// Money whose meaning the app cannot know (a correction typed by hand, a wallet top-up, cash paid back after a cancelled expense) goes to
/// 471 Suspense for the accountant to classify.
/// </summary>
public sealed partial class BooksPosting(ErpDbContext db) : IBooksPosting
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>A line before it is saved: a role, and a signed amount in the main currency (positive is a debit).</summary>
    private sealed record Line(string Role, decimal Amount, string? Memo = null, int? CustomerId = null, int? SupplierId = null, int? CurrencyId = null,
        decimal? CurrencyAmount = null);

    /// <summary>An entry before it is numbered. <paramref name="Plug"/> is the line that takes any rounding, so debits always equal credits.</summary>
    private sealed record Draft(DateTime DateUtc, string Source, int SourceId, string? SourceNumber, string Description, List<Line> Lines, int Plug);

    public async Task<int> SyncAsync()
    {
        await OneAtATime.WaitAsync();
        try
        {
            var accounts = await ChartOfAccounts.EnsureAsync(db);
            var posted = (await db.JournalEntries.AsNoTracking().Where(e => e.SourceId != null).Select(e => new { e.Source, e.SourceId }).ToListAsync())
                .Select(e => (e.Source, e.SourceId!.Value)).ToHashSet();

            var money = await Money.LoadAsync(db);
            var drafts = new List<Draft>();
            await SalesAsync(drafts, posted, money);
            await ReturnsAsync(drafts, posted, money);
            await PurchasesAsync(drafts, posted, money);
            await ExpensesAsync(drafts, posted, money);
            await VouchersAsync(drafts, posted, money);
            await CorrectionsAsync(drafts, posted, money);
            await DrawerAsync(drafts, posted, money);
            await WalletAsync(drafts, posted, money);
            await DonationsAsync(drafts, posted, money);
            if (drafts.Count == 0) return 0;

            return await SaveAsync(drafts, accounts, money);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    // ---- saving ---------------------------------------------------------------------------------------------------

    private async Task<int> SaveAsync(List<Draft> drafts, Dictionary<string, LedgerAccount> accounts, Money money)
    {
        var closed = await BooksLock.ClosedYearsAsync(db);
        var next = (await db.JournalEntries.GroupBy(e => e.Year).Select(g => new { g.Key, Max = g.Max(e => e.Sequence) }).ToListAsync())
            .ToDictionary(g => g.Key, g => g.Max);
        var made = 0;

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            made = 0;
            await using var transaction = await db.Database.BeginTransactionAsync();
            foreach (var draft in drafts.OrderBy(d => d.DateUtc).ThenBy(d => d.Source).ThenBy(d => d.SourceId))
            {
                if (draft.Lines.All(l => l.Amount == 0)) continue;

                // A document dated in a closed year counts on the first day after the last closed year.
                var date = draft.DateUtc;
                var year = date.UtcToLocal().Year;
                var late = closed.Contains(year);
                if (late)
                {
                    while (closed.Contains(year)) year++;
                    date = new DateTime(year, 1, 1).LocalToUtc();
                }

                var sequence = next.GetValueOrDefault(year) + 1;
                next[year] = sequence;
                var rate = money.MainToLbp(draft.DateUtc);
                var entry = new JournalEntry
                {
                    Year = year,
                    Sequence = sequence,
                    Number = JournalEntry.FormatNumber(year, sequence),
                    EntryDate = date,
                    Description = Clip(draft.Description, 300),
                    Source = draft.Source,
                    SourceId = draft.SourceId,
                    SourceNumber = draft.SourceNumber is null ? null : Clip(draft.SourceNumber, 50),
                    LbpRate = rate,
                    IsLate = late,
                    Lines = BalancedLines(draft, accounts, rate),
                };
                db.JournalEntries.Add(entry);
                made++;
                if (made % 500 == 0)
                {
                    await db.SaveChangesAsync();
                    db.ChangeTracker.Clear();
                }
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
        db.ChangeTracker.Clear();
        return made;
    }

    /// <summary>Rounds each line, puts what rounding left over on the plug line (main and pounds), and splits signs into debit and credit.</summary>
    private static List<JournalLine> BalancedLines(Draft draft, Dictionary<string, LedgerAccount> accounts, decimal rate)
    {
        var amounts = draft.Lines.Select(l => Math.Round(l.Amount, 2, MidpointRounding.AwayFromZero)).ToArray();
        amounts[draft.Plug] -= amounts.Sum();
        var pounds = amounts.Select(a => Math.Round(a * rate, 0, MidpointRounding.AwayFromZero)).ToArray();
        pounds[draft.Plug] -= pounds.Sum();

        var lines = new List<JournalLine>();
        for (var i = 0; i < draft.Lines.Count; i++)
        {
            if (amounts[i] == 0 && pounds[i] == 0) continue;
            var line = draft.Lines[i];
            var account = accounts.TryGetValue(line.Role, out var a) ? a : accounts[ExpenseRole("Other")];
            lines.Add(new JournalLine
            {
                AccountId = account.Id,
                Debit = Math.Max(amounts[i], 0),
                Credit = Math.Max(-amounts[i], 0),
                DebitLbp = Math.Max(pounds[i], 0),
                CreditLbp = Math.Max(-pounds[i], 0),
                Memo = line.Memo is null ? null : Clip(line.Memo, 200),
                CustomerId = line.CustomerId,
                SupplierId = line.SupplierId,
                CurrencyId = line.CurrencyId,
                CurrencyAmount = line.CurrencyAmount,
            });
        }
        return lines;
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];

    private static Draft Negated(Draft draft, string source, DateTime date, string description)
        => draft with
        {
            Source = source,
            DateUtc = date,
            Description = description,
            Lines = draft.Lines.Select(l => l with { Amount = -l.Amount, CurrencyAmount = -l.CurrencyAmount }).ToList(),
        };

    // ---- sales and returns ----------------------------------------------------------------------------------------

    private async Task SalesAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var receipts = await db.Receipts.AsNoTracking().IgnoreQueryFilters().Where(r => !r.IsDeleted)
            .Include(r => r.Currency).Include(r => r.PaymentMethod)
            .Include(r => r.ReceiptItems).Include(r => r.ReceiptPayments).ThenInclude(p => p.PaymentMethod)
            .Where(r => !db.JournalEntries.Any(e => e.Source == JournalSources.Sale && e.SourceId == r.Id)
                        || (r.IsVoid && !db.JournalEntries.Any(e => e.Source == JournalSources.SaleVoid && e.SourceId == r.Id)))
            .AsSplitQuery()
            .ToListAsync();
        if (receipts.Count == 0) return;

        var orderIds = receipts.Select(r => r.OrderId).ToList();
        var debtRows = (await db.CustomerDebtTransactions.AsNoTracking()
                .Where(t => t.OrderId != null && orderIds.Contains(t.OrderId.Value) && t.Type == CustomerDebtTransactionType.Sale)
                .Select(t => new { OrderId = t.OrderId!.Value, t.Amount }).ToListAsync())
            .GroupBy(t => t.OrderId).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single().Amount);
        var walletMethods = (await db.Wallets.AsNoTracking().Select(w => w.PaymentMethodId).ToListAsync()).ToHashSet();

        foreach (var r in receipts)
        {
            var sale = SaleOf(r, money, walletMethods, debtRows.TryGetValue(r.OrderId, out var debt) ? debt : null);
            if (!posted.Contains((JournalSources.Sale, r.Id))) drafts.Add(sale);
            if (r.IsVoid && !posted.Contains((JournalSources.SaleVoid, r.Id)))
                drafts.Add(Negated(sale, JournalSources.SaleVoid, r.VoidDate ?? r.ReceiptDate, $"Sale {r.ReceiptNumber} voided{(r.VoidReason is null ? "" : $": {r.VoidReason}")}"));
        }
    }

    private static Draft SaleOf(Receipt r, Money money, HashSet<int> walletMethods, decimal? debtInMain)
    {
        decimal Main(decimal amount) => money.ToMain(amount, r.CurrencyId, r.ReceiptDate, r.LbpRate);
        int? Foreign(int currencyId) => currencyId == money.MainId ? null : currencyId;

        var payments = r.ReceiptPayments.Where(p => !p.IsDeleted).Select(p => (Method: p.PaymentMethod, p.PaymentMethodId, p.Amount)).ToList();
        if (payments.Count == 0) payments.Add((r.PaymentMethod, r.PaymentMethodId, r.TotalAmount));

        var lines = new List<Line>();
        foreach (var (method, methodId, amount) in payments)
        {
            var name = method?.Name;
            if (string.Equals(name, POSCheckoutService.DebtPaymentMethodName, StringComparison.OrdinalIgnoreCase))
                lines.Add(new(Customers, payments.Count == 1 && debtInMain is { } debt ? debt : Main(amount), "On account", CustomerId: r.CustomerId,
                    CurrencyId: Foreign(r.CurrencyId), CurrencyAmount: amount));
            else
                lines.Add(new(MethodRole(name, methodId, walletMethods), Main(amount), name, CurrencyId: Foreign(r.CurrencyId), CurrencyAmount: amount));
        }

        // VAT (or the old tax added on top) is owed to the state; the rest of what was paid is the sale, which also takes any rounding.
        if (r.TaxAmount != 0) lines.Add(new(VatCollected, -Main(r.TaxAmount), "VAT", CurrencyId: Foreign(r.CurrencyId), CurrencyAmount: -r.TaxAmount));
        lines.Add(new(ChartOfAccounts.Sales, -(lines.Sum(l => l.Amount)), "Sales"));
        var plug = lines.Count - 1;

        // What the goods sold cost leaves the stock. Lines from before costs were kept on the sale have none.
        var cost = r.ReceiptItems.Where(i => !i.IsDeleted && i.UnitCost is not null).Sum(i => i.UnitCost!.Value * i.Quantity);
        if (cost != 0)
        {
            lines.Add(new(CostOfSales, Main(cost), "Cost of goods sold"));
            lines.Add(new(Stock, -Main(cost), "Cost of goods sold"));
        }
        return new Draft(r.ReceiptDate, JournalSources.Sale, r.Id, r.ReceiptNumber, $"Sale {r.ReceiptNumber}", lines, plug);
    }

    /// <summary>Where a sale's payment went: the wallet's own method, a card, cash, a cheque, the bank, or Suspense for anything else.</summary>
    private static string MethodRole(string? name, int methodId, HashSet<int> walletMethods)
    {
        if (walletMethods.Contains(methodId)) return ChartOfAccounts.Wallet;
        switch (PaymentKinds.Of(name))
        {
            case PaymentKind.Cash: return Cash;
            case PaymentKind.Card: return Cards;
        }
        var lower = name!.ToLowerInvariant();
        if (lower.Contains("whish")) return ChartOfAccounts.Wallet;
        if (lower.Contains("cheque") || lower.Contains("check")) return Cheques;
        if (lower.Contains("bank") || lower.Contains("transfer")) return Bank;
        return Suspense;
    }

    private async Task ReturnsAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var notes = await db.CreditNotes.AsNoTracking()
            .Where(n => !db.JournalEntries.Any(e => e.Source == JournalSources.Return && e.SourceId == n.Id))
            .Include(n => n.Items).Include(n => n.Receipt)
            .AsSplitQuery()
            .ToListAsync();
        var debtIds = notes.Where(n => n.CustomerDebtTransactionId != null).Select(n => n.CustomerDebtTransactionId!.Value).ToList();
        var debt = await db.CustomerDebtTransactions.AsNoTracking().Where(t => debtIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Amount);

        foreach (var n in notes)
        {
            decimal Main(decimal amount) => money.ToMain(amount, n.CurrencyId, n.CreditDate, n.Receipt.LbpRate);
            int? foreign = n.CurrencyId == money.MainId ? null : n.CurrencyId;
            var refund = n.RefundMethod switch
            {
                CreditRefundMethod.Cash => new Line(Cash, -Main(n.Total), "Cash refund", CurrencyId: foreign, CurrencyAmount: -n.Total),
                CreditRefundMethod.Account => new Line(Customers,
                    n.CustomerDebtTransactionId is { } id && debt.TryGetValue(id, out var row) ? row : -Main(n.Total), "Taken off their account",
                    CustomerId: n.CustomerId, CurrencyId: foreign, CurrencyAmount: -n.Total),
                CreditRefundMethod.Whish => new Line(ChartOfAccounts.Wallet, -Main(n.Total), "Whish refund", CurrencyId: foreign, CurrencyAmount: -n.Total),
                _ => new Line(Suspense, -Main(n.Total), "Refund, other way", CurrencyId: foreign, CurrencyAmount: -n.Total),
            };
            var lines = new List<Line> { refund };
            if (n.TaxAmount != 0) lines.Add(new(VatCollected, Main(n.TaxAmount), "VAT given back"));
            lines.Add(new(SalesReturns, -lines.Sum(l => l.Amount), "Returned goods"));
            var plug = lines.Count - 1;

            var restocked = n.Items.Where(i => i.Restocked && i.Cost is not null).Sum(i => i.Cost!.Value);
            if (restocked != 0)
            {
                lines.Add(new(Stock, Main(restocked), "Back into stock"));
                lines.Add(new(CostOfSales, -Main(restocked), "Back into stock"));
            }
            drafts.Add(new Draft(n.CreditDate, JournalSources.Return, n.Id, n.Number, $"Return {n.Number} of sale {n.Receipt.ReceiptNumber}", lines, plug));
        }
    }

    // ---- buying and paying ----------------------------------------------------------------------------------------

    private async Task PurchasesAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var purchases = await db.Purchases.AsNoTracking().Include(p => p.Supplier)
            .Where(p => !db.JournalEntries.Any(e => e.Source == JournalSources.Purchase && e.SourceId == p.Id)
                        || (p.Status == PurchaseStatus.Cancelled && !db.JournalEntries.Any(e => e.Source == JournalSources.PurchaseCancel && e.SourceId == p.Id)))
            .ToListAsync();
        foreach (var p in purchases)
        {
            decimal Main(decimal amount) => money.ToMain(amount, p.CurrencyId, p.PurchaseDate, p.LbpRate);
            int? foreign = p.CurrencyId == money.MainId ? null : p.CurrencyId;
            var vat = p.VatMode == PurchaseVatMode.None ? 0 : p.VatAmount;
            var goods = new List<Line>
            {
                new(Suppliers, -Main(p.Total), p.SupplierReference is null ? "Goods received" : $"Their invoice {p.SupplierReference}", SupplierId: p.SupplierId,
                    CurrencyId: foreign, CurrencyAmount: -p.Total),
            };
            if (vat != 0) goods.Add(new(VatDeductible, Main(vat), "VAT paid"));
            goods.Add(new(Stock, -goods.Sum(l => l.Amount), "Goods received"));
            var plug = goods.Count - 1;

            if (!posted.Contains((JournalSources.Purchase, p.Id)))
            {
                var lines = new List<Line>(goods);
                if (p.AmountPaid > 0)
                {
                    lines.Add(new(Suppliers, Main(p.AmountPaid), "Paid on receipt", SupplierId: p.SupplierId, CurrencyId: foreign, CurrencyAmount: p.AmountPaid));
                    lines.Add(new(p.CashDropId is null ? Suspense : Cash, -Main(p.AmountPaid), "Paid on receipt"));
                }
                drafts.Add(new Draft(p.PurchaseDate, JournalSources.Purchase, p.Id, p.Number, $"Purchase {p.Number} from {p.Supplier.Name}", lines, plug));
            }
            // A cancelled purchase gives the goods back; what was paid stays paid, so the supplier then owes it back.
            if (p.Status == PurchaseStatus.Cancelled && !posted.Contains((JournalSources.PurchaseCancel, p.Id)))
                drafts.Add(Negated(new Draft(p.PurchaseDate, JournalSources.PurchaseCancel, p.Id, p.Number, "", goods, plug),
                    JournalSources.PurchaseCancel, p.CancelledAt ?? p.PurchaseDate, $"Purchase {p.Number} cancelled{(p.CancelReason is null ? "" : $": {p.CancelReason}")}"));
        }
    }

    private static string PaidFromRole(ExpensePaidFrom? from) => from switch
    {
        ExpensePaidFrom.Drawer => Cash,
        ExpensePaidFrom.Whish => ChartOfAccounts.Wallet,
        ExpensePaidFrom.Bank => Bank,
        _ => Suspense,
    };

    private async Task ExpensesAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var expenses = await db.Expenses.AsNoTracking()
            .Where(x => !db.JournalEntries.Any(e => e.Source == JournalSources.Expense && e.SourceId == x.Id)
                        || (x.Status == ExpenseStatus.Cancelled && !db.JournalEntries.Any(e => e.Source == JournalSources.ExpenseCancel && e.SourceId == x.Id)))
            .ToListAsync();
        var roles = (await db.LedgerAccounts.AsNoTracking().Where(a => a.Role != null).Select(a => a.Role!).ToListAsync()).ToHashSet();
        foreach (var x in expenses)
        {
            decimal Main(decimal amount) => money.ToMain(amount, x.CurrencyId, x.ExpenseDate, x.LbpRate);
            int? foreign = x.CurrencyId == money.MainId ? null : x.CurrencyId;
            var role = roles.Contains(ExpenseRole(x.Category)) ? ExpenseRole(x.Category) : ExpenseRole("Other");
            var memo = x.Payee is null ? x.Category : $"{x.Category}, {x.Payee}";
            var lines = new List<Line> { new(PaidFromRole(x.PaidFrom), -Main(x.Amount), memo, CurrencyId: foreign, CurrencyAmount: -x.Amount) };
            if (x.VatAmount != 0) lines.Add(new(VatDeductible, Main(x.VatAmount), "VAT paid"));
            lines.Add(new(role, -lines.Sum(l => l.Amount), memo));
            var expense = new Draft(x.ExpenseDate, JournalSources.Expense, x.Id, x.Number, $"Expense {x.Number}: {memo}", lines, lines.Count - 1);
            if (!posted.Contains((JournalSources.Expense, x.Id))) drafts.Add(expense);

            // Cancelling an expense does not bring the money back: it waits in Suspense until the owner says where it went.
            if (x.Status == ExpenseStatus.Cancelled && !posted.Contains((JournalSources.ExpenseCancel, x.Id)))
            {
                var undo = Negated(expense, JournalSources.ExpenseCancel, x.CancelledAt ?? x.ExpenseDate, $"Expense {x.Number} cancelled");
                undo.Lines[0] = undo.Lines[0] with { Role = Suspense, Memo = "Money not returned: to classify" };
                drafts.Add(undo);
            }
        }
    }

    private static string VoucherRole(VoucherMethod method) => method switch
    {
        VoucherMethod.Cash => Cash,
        VoucherMethod.Whish => ChartOfAccounts.Wallet,
        VoucherMethod.Card => Cards,
        VoucherMethod.Bank => Bank,
        VoucherMethod.Cheque => Cheques,
        _ => Suspense,
    };

    private async Task VouchersAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var vouchers = await db.MoneyVouchers.AsNoTracking().Include(v => v.Customer).Include(v => v.Supplier)
            .Where(v => !db.JournalEntries.Any(e => e.Source == JournalSources.Voucher && e.SourceId == v.Id)
                        || (v.IsCancelled && !db.JournalEntries.Any(e => e.Source == JournalSources.VoucherCancel && e.SourceId == v.Id)))
            .ToListAsync();
        foreach (var v in vouchers)
        {
            int? foreign = v.CurrencyId == money.MainId ? null : v.CurrencyId;
            var paid = new Line(VoucherRole(v.Method), money.ToMain(v.Amount, v.CurrencyId, v.VoucherDate, v.LbpRate), v.Method.ToString(),
                CurrencyId: foreign, CurrencyAmount: v.Amount);
            Draft draft;
            if (v.Kind == VoucherKind.Receipt)
            {
                // A customer's account is kept in the main currency: the account side is exactly what their balance moved by.
                var name = v.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : "";
                draft = new Draft(v.VoucherDate, JournalSources.Voucher, v.Id, v.Number, $"Receipt voucher {v.Number} from {name}",
                    [paid, new(Customers, -v.AccountAmount, "Paid towards their account", CustomerId: v.CustomerId)], 0);
            }
            else
            {
                var supplierCurrency = v.Supplier?.CurrencyId ?? money.MainId;
                var owed = money.ToMain(v.AccountAmount, supplierCurrency, v.VoucherDate, supplierCurrency == v.CurrencyId ? v.LbpRate : null);
                draft = new Draft(v.VoucherDate, JournalSources.Voucher, v.Id, v.Number, $"Payment voucher {v.Number} to {v.Supplier?.Name}",
                    [paid with { Amount = -paid.Amount, CurrencyAmount = -paid.CurrencyAmount },
                     new(Suppliers, owed, "Paid towards what we owe", SupplierId: v.SupplierId,
                         CurrencyId: supplierCurrency == money.MainId ? null : supplierCurrency, CurrencyAmount: v.AccountAmount)], 0);
            }
            if (!posted.Contains((JournalSources.Voucher, v.Id))) drafts.Add(draft);
            if (v.IsCancelled && !posted.Contains((JournalSources.VoucherCancel, v.Id)))
                drafts.Add(Negated(draft, JournalSources.VoucherCancel, v.CancelledAt ?? v.VoucherDate, $"Voucher {v.Number} cancelled: {v.CancelReason}"));
        }
    }

    [GeneratedRegex(@"^PUR-\d+.*: cancelled$")]
    private static partial Regex PurchaseCancelNote();

    private async Task CorrectionsAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var customerRows = await db.CustomerDebtTransactions.AsNoTracking().Include(t => t.Customer)
            .Where(t => t.Type == CustomerDebtTransactionType.ManualAdjustment
                        && !db.JournalEntries.Any(e => e.Source == JournalSources.CustomerCorrection && e.SourceId == t.Id))
            .ToListAsync();
        foreach (var t in customerRows)
        {
            var name = t.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : "";
            drafts.Add(new Draft(t.CreatedAt, JournalSources.CustomerCorrection, t.Id, null, $"Balance of {name} corrected: {t.Note}",
                [new(Customers, t.Amount, t.Note, CustomerId: t.CustomerId), new(Suspense, -t.Amount, "Correction: to classify")], 1));
        }

        // The ledger row a purchase cancel writes is the supplier side of that cancel, already in its own entry.
        var supplierRows = (await db.SupplierDebtTransactions.AsNoTracking().Include(t => t.Supplier)
                .Where(t => t.Type == SupplierDebtTransactionType.ManualAdjustment
                            && !db.JournalEntries.Any(e => e.Source == JournalSources.SupplierCorrection && e.SourceId == t.Id))
                .ToListAsync())
            .Where(t => t.Note is null || !PurchaseCancelNote().IsMatch(t.Note));
        foreach (var t in supplierRows)
        {
            var currency = t.CurrencyId ?? t.Supplier.CurrencyId;
            var amount = money.ToMain(t.Amount, currency, t.CreatedAt, null);
            drafts.Add(new Draft(t.CreatedAt, JournalSources.SupplierCorrection, t.Id, null, $"Balance of {t.Supplier.Name} corrected: {t.Note}",
                [new(Suppliers, -amount, t.Note, SupplierId: t.SupplierId, CurrencyId: currency == money.MainId ? null : currency, CurrencyAmount: -t.Amount),
                 new(Suspense, amount, "Correction: to classify")], 1));
        }
    }

    // ---- the drawer, the wallet, donations ------------------------------------------------------------------------

    [GeneratedRegex(@"^Cancelled (RV|PV)-\d+")]
    private static partial Regex VoucherReversal();

    private async Task DrawerAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        // Drops that belong to a document are posted with it (expense, return, purchase, voucher, donation).
        var linked = (await db.Expenses.Where(x => x.CashDropId != null).Select(x => x.CashDropId!.Value)
            .Concat(db.CreditNotes.Where(x => x.CashDropId != null).Select(x => x.CashDropId!.Value))
            .Concat(db.Purchases.Where(x => x.CashDropId != null).Select(x => x.CashDropId!.Value))
            .Concat(db.MoneyVouchers.Where(x => x.CashDropId != null).Select(x => x.CashDropId!.Value))
            .Concat(db.Donations.Where(x => x.CashDropId != null).Select(x => x.CashDropId!.Value))
            .ToListAsync()).ToHashSet();
        var drops = (await db.Set<CashDrop>().AsNoTracking()
                .Where(d => !db.JournalEntries.Any(e => e.Source == JournalSources.CashDrop && e.SourceId == d.Id))
                .ToListAsync())
            .Where(d => !linked.Contains(d.Id) && !(d.Reason is { } reason && VoucherReversal().IsMatch(reason)));
        foreach (var d in drops)
        {
            var why = string.Join(": ", new[] { d.Reason, d.Notes }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var description = d.Amount >= 0 ? $"Cash taken out of the drawer{(why.Length > 0 ? $": {why}" : "")}" : $"Cash put into the drawer{(why.Length > 0 ? $": {why}" : "")}";
            drafts.Add(new Draft(d.DroppedAt, JournalSources.CashDrop, d.Id, null, description,
                [new(Transfers, d.Amount, why.Length > 0 ? why : null), new(Cash, -d.Amount, null, CurrencyId: d.CurrencyId, CurrencyAmount: d.CurrencyAmount is { } c ? -c : null)], 0));
        }

        // What the count found against what the drawer should have held, at close.
        var sessions = await db.Set<CashDrawerSession>().AsNoTracking()
            .Where(s => !s.IsOpen && s.ClosedAt != null && s.ActualCash != null && s.ExpectedCash != null && s.ActualCash != s.ExpectedCash
                        && !db.JournalEntries.Any(e => e.Source == JournalSources.DrawerCount && e.SourceId == s.Id))
            .ToListAsync();
        foreach (var s in sessions)
        {
            var difference = s.ActualCash!.Value - s.ExpectedCash!.Value;
            drafts.Add(new Draft(s.ClosedAt!.Value, JournalSources.DrawerCount, s.Id, $"Session #{s.Id}",
                difference > 0 ? $"Drawer #{s.Id} counted over" : $"Drawer #{s.Id} counted short",
                [new(Cash, difference, "Count at close"), new(difference > 0 ? CashOver : CashShort, -difference, "Count at close")], 1));
        }
    }

    private async Task WalletAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var linked = (await db.Expenses.Where(x => x.WalletTransactionId != null).Select(x => x.WalletTransactionId!.Value)
            .Concat(db.CreditNotes.Where(x => x.WalletTransactionId != null).Select(x => x.WalletTransactionId!.Value))
            .Concat(db.MoneyVouchers.Where(x => x.WalletTransactionId != null).Select(x => x.WalletTransactionId!.Value))
            .Concat(db.Donations.Where(x => x.WalletTransactionId != null).Select(x => x.WalletTransactionId!.Value))
            .ToListAsync()).ToHashSet();
        // Sales and their voids are posted with the sale; a cancelled voucher's own reversal with the voucher.
        var rows = (await db.WalletTransactions.AsNoTracking()
                .Where(t => t.Type != WalletTransactionType.Sale && t.Type != WalletTransactionType.SaleReversal
                            && !db.JournalEntries.Any(e => e.Source == JournalSources.Wallet && e.SourceId == t.Id))
                .ToListAsync())
            .Where(t => !linked.Contains(t.Id) && !(t.ReversesId is { } r && linked.Contains(r)));
        foreach (var t in rows)
        {
            var amount = money.ToMain(t.Amount, t.CurrencyId, t.OccurredAt, null);
            var other = t.Type == WalletTransactionType.Fee ? WalletFees : Suspense;
            drafts.Add(new Draft(t.OccurredAt, JournalSources.Wallet, t.Id, t.Reference, $"Whish {t.Type.ToString().ToLowerInvariant()}{(t.Notes is null ? "" : $": {t.Notes}")}",
                [new(ChartOfAccounts.Wallet, amount, t.Notes, CurrencyId: t.CurrencyId == money.MainId ? null : t.CurrencyId, CurrencyAmount: t.Amount),
                 new(other, -amount, t.Type == WalletTransactionType.Fee ? "Fee" : "To classify")], 1));
        }
    }

    private async Task DonationsAsync(List<Draft> drafts, HashSet<(string, int)> posted, Money money)
    {
        var donations = await db.Donations.AsNoTracking()
            .Where(d => !db.JournalEntries.Any(e => e.Source == JournalSources.Donation && e.SourceId == d.Id)
                        || (d.Status == DonationStatus.Cancelled && !db.JournalEntries.Any(e => e.Source == JournalSources.DonationCancel && e.SourceId == d.Id)))
            .ToListAsync();
        foreach (var d in donations)
        {
            var goods = d.Kind == DonationKind.Goods;
            var from = goods ? Stock : PaidFromRole(d.PaidFrom);
            var given = new Draft(d.DonationDate, JournalSources.Donation, d.Id, d.Number, $"Donation {d.Number}{(d.Recipient is null ? "" : $" to {d.Recipient}")}",
                [new(Donations, d.TotalCost, d.Recipient), new(from, -d.TotalCost, goods ? "Goods given away" : "Money given away")], 1);
            if (!posted.Contains((JournalSources.Donation, d.Id))) drafts.Add(given);
            if (d.Status == DonationStatus.Cancelled && !posted.Contains((JournalSources.DonationCancel, d.Id)))
            {
                // Goods come back into stock; money given does not come back, so it waits in Suspense.
                var undo = Negated(given, JournalSources.DonationCancel, d.CancelledAt ?? d.DonationDate, $"Donation {d.Number} cancelled");
                if (!goods) undo.Lines[1] = undo.Lines[1] with { Role = Suspense, Memo = "Money not returned: to classify" };
                drafts.Add(undo);
            }
        }
    }

    // ---- money ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The shop's main currency and the pound rate of each day. A day's rate comes from the documents in the main currency that saved one
    /// (every sale does since Dec 2026); a day without any takes the nearest day before it, then today's rate.
    /// </summary>
    internal sealed class Money
    {
        private readonly List<Currency> _currencies;
        private readonly Currency _main;
        private readonly Currency? _lbp;
        private readonly DateTime[] _days;
        private readonly decimal[] _rates;

        private Money(List<Currency> currencies, Currency main, Currency? lbp, SortedDictionary<DateTime, decimal> days)
        {
            _currencies = currencies;
            _main = main;
            _lbp = lbp;
            _days = days.Keys.ToArray();
            _rates = days.Values.ToArray();
        }

        public int MainId => _main.Id;

        public static async Task<Money> LoadAsync(ErpDbContext db)
        {
            var currencies = await db.Currencies.AsNoTracking().ToListAsync();
            var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).First();
            var lbp = currencies.FirstOrDefault(c => c.Code == "LBP");
            var days = new SortedDictionary<DateTime, decimal>();
            if (main.Code != "LBP")
            {
                var seen = await db.Receipts.AsNoTracking().Where(r => r.CurrencyId == main.Id && r.LbpRate != null).Select(r => new { r.ReceiptDate, r.LbpRate })
                    .Concat(db.Purchases.Where(p => p.CurrencyId == main.Id && p.LbpRate != null).Select(p => new { ReceiptDate = p.PurchaseDate, p.LbpRate }))
                    .Concat(db.Expenses.Where(x => x.CurrencyId == main.Id && x.LbpRate != null).Select(x => new { ReceiptDate = x.ExpenseDate, x.LbpRate }))
                    .ToListAsync();
                foreach (var s in seen.Where(s => s.LbpRate > 0)) days[s.ReceiptDate.UtcToLocal().Date] = s.LbpRate!.Value;
            }
            return new Money(currencies, main, lbp, days);
        }

        /// <summary>Pounds for one unit of the main currency on the local day of <paramref name="utc"/>.</summary>
        public decimal MainToLbp(DateTime utc)
        {
            if (_main.Code == "LBP") return 1;
            var day = utc.UtcToLocal().Date;
            var i = Array.BinarySearch(_days, day);
            if (i < 0) i = ~i - 1;
            if (i >= 0) return _rates[i];
            if (_days.Length > 0) return _rates[0];
            return _lbp is null ? 0 : PriceRules.ConvertViaUsd(1m, _main, _lbp);
        }

        /// <param name="lbpRate">Pounds for one unit of <paramref name="currencyId"/> as the document saved it, when it did.</param>
        public decimal ToMain(decimal amount, int currencyId, DateTime utc, decimal? lbpRate)
        {
            if (currencyId == _main.Id || amount == 0) return amount;
            var currency = _currencies.FirstOrDefault(c => c.Id == currencyId);
            var mainToLbp = MainToLbp(utc);
            if (currency?.Code == "LBP" && mainToLbp > 0) return amount / mainToLbp;
            if (lbpRate is > 0 and { } rate && mainToLbp > 0) return amount * rate / mainToLbp;
            return currency is null ? amount : PriceRules.ConvertViaUsd(amount, currency, _main);
        }
    }
}
