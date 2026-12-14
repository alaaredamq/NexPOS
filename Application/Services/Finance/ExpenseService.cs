using Application.IServices.Base;
using Application.IServices.Finance;
using Application.Services.Sales;
using Application.Services.Vat;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Sales;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Finance;

public sealed class ExpenseService(ErpDbContext db, ICurrencyConversionService conversion, IAuditTrail audit) : IExpenseService
{
    private const int MoneyDecimals = 2;

    /// <summary>What a Lebanese shop usually pays for, offered first in the form (any other text is allowed).</summary>
    public static readonly string[] UsualCategories =
    [
        "Rent", "Salaries", "Electricity & generator", "Water", "Internet & phone", "Transport & fuel",
        "Maintenance & repairs", "Cleaning & supplies", "Marketing", "Fees & taxes", "Other",
    ];

    // ---- save -------------------------------------------------------------------------------------------------

    public async Task<Expense> CreateAsync(NewExpense request, int userId)
    {
        var category = Clean(request.Category, 60) ?? throw new ExpenseRuleException(ExpenseRuleException.CategoryRequired, "Pick or type a category.");
        // The same category spelled the same way every time, so the totals by category do not split ("rent" -> "Rent").
        category = UsualCategories.FirstOrDefault(c => c.Equals(category, StringComparison.OrdinalIgnoreCase))
            ?? await db.Expenses.AsNoTracking().Where(e => e.Category.ToLower() == category.ToLower()).Select(e => e.Category).FirstOrDefaultAsync()
            ?? category;

        var amount = Math.Round(request.Amount, MoneyDecimals);
        if (amount <= 0)
            throw new ExpenseRuleException(ExpenseRuleException.BadAmount, "The amount must be above zero.");
        if (request.Day.Date > DateTime.Now.Date)
            throw new ExpenseRuleException(ExpenseRuleException.FutureDate, "The date cannot be in the future.");
        if (!await db.Currencies.AnyAsync(c => c.Id == request.CurrencyId))
            throw new ExpenseRuleException(ExpenseRuleException.UnknownCurrency, "Pick the currency it was paid in.");

        // VAT only for a VAT-registered shop; it is part of the amount, never more than it.
        var settings = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync();
        var vat = settings is { VatRegistered: true } ? Math.Round(request.VatAmount, MoneyDecimals) : 0m;
        if (vat < 0 || vat >= amount)
            throw new ExpenseRuleException(ExpenseRuleException.BadVat, "The VAT must be part of the amount.");
        // An expense with VAT belongs in its day's VAT return: a filed one cannot take it any more.
        if (vat != 0)
            await FiledPeriod.EnsureDayOpenAsync(db, request.Day, "An expense with VAT");

        // Where the money comes from is checked up front, so nothing is half-saved.
        CashDrawerSession? drawer = null;
        Wallet? wallet = null;
        if (request.PaidFrom == ExpensePaidFrom.Drawer)
        {
            drawer = await db.Set<CashDrawerSession>().AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId && s.IsOpen && !s.IsDeleted)
                ?? throw new ExpenseRuleException(ExpenseRuleException.DrawerNotOpen, "Open your cash drawer first to pay from it.");
        }
        else if (request.PaidFrom == ExpensePaidFrom.Whish)
        {
            wallet = await db.Wallets.AsNoTracking().Where(w => w.Provider == WalletProvider.Whish && w.IsActive && !w.IsDeleted).OrderBy(w => w.Id).FirstOrDefaultAsync()
                ?? throw new ExpenseRuleException(ExpenseRuleException.NoWhishWallet, "Set up the shop's Whish wallet first.");
        }

        var today = DateTime.Now.Date;
        var expense = new Expense
        {
            // The picked day at midday, so it stays on that day in any time zone; today keeps the real time.
            ExpenseDate = request.Day.Date == today ? DateTime.UtcNow : request.Day.Date.AddHours(12).LocalToUtc(),
            Category = category,
            Payee = Clean(request.Payee, 100),
            Reference = Clean(request.Reference, 100),
            Notes = Clean(request.Notes, 500),
            Amount = amount,
            CurrencyId = request.CurrencyId,
            VatAmount = vat,
            VatAmountLbp = vat > 0 ? await VatLbp.ConvertAsync(db, vat, request.CurrencyId) : null,
            LbpRate = await VatLbp.RateAsync(db, request.CurrencyId),
            PayeeVatNumber = Clean(request.PayeeVatNumber, 50),
            PaidFrom = request.PaidFrom,
            UserId = userId,
        };

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Expenses.Add(expense);
            await db.SaveChangesAsync();

            var label = expense.Payee is null ? $"{expense.Number} {category}" : $"{expense.Number} {category} - {expense.Payee}";
            if (drawer is not null)
            {
                // The drop is worth so much in the shop's main currency, and takes the notes the expense was paid with.
                var mainCurrencyId = await conversion.GetSystemDefaultCurrencyIdAsync();
                var inMain = Math.Round(await conversion.ConvertAmountAsync(amount, request.CurrencyId, mainCurrencyId), MoneyDecimals);
                var drop = await new CashDrop(drawer.Id, userId, inMain, $"Expense {expense.Number}", label).TakenInAsync(db, request.CurrencyId, amount);
                db.Set<CashDrop>().Add(drop);
                await db.SaveChangesAsync();
                expense.CashDropId = drop.Id;
            }
            else if (wallet is not null)
            {
                var row = new WalletTransaction(wallet.Id, WalletTransactionType.Withdrawal, -amount, request.CurrencyId, userId, expense.Reference, label);
                db.WalletTransactions.Add(row);
                await db.SaveChangesAsync();
                expense.WalletTransactionId = row.Id;
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        audit.LogBusiness(AuditActions.ExpenseRecorded,
            $"Expense {expense.Number} recorded: {category} {amount:0.##}{(expense.Payee is null ? "" : $" to '{expense.Payee}'")}, paid from {request.PaidFrom}",
            nameof(Expense), entityId: expense.Id, entityLabel: expense.Number,
            details: new { expense.Id, category, expense.Payee, amount, expense.CurrencyId, vat, paidFrom = request.PaidFrom.ToString(), expense.CashDropId, expense.WalletTransactionId });

        return (await GetAsync(expense.Id))!;
    }

    // ---- cancel -----------------------------------------------------------------------------------------------

    public async Task<Expense?> CancelAsync(int id, int userId, string? reason)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id);
        if (expense is null) return null;
        if (expense.Status == ExpenseStatus.Cancelled)
            throw new ExpenseRuleException(ExpenseRuleException.AlreadyCancelled, "This expense is already cancelled.");
        if (expense.VatAmount != 0)
            await FiledPeriod.EnsureOpenAsync(db, expense.ExpenseDate, $"Expense {expense.Number}");

        expense.Status = ExpenseStatus.Cancelled;
        expense.CancelledAt = DateTime.UtcNow;
        expense.CancelledByUserId = userId;
        expense.CancelReason = Clean(reason, 500);
        expense.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        audit.LogBusiness(AuditActions.ExpenseCancelled, $"Expense {expense.Number} cancelled{(expense.CancelReason is null ? "" : $": {expense.CancelReason}")}",
            nameof(Expense), entityId: expense.Id, entityLabel: expense.Number, details: new { expense.Id, expense.CancelReason });
        return await GetAsync(id);
    }

    // ---- reads ------------------------------------------------------------------------------------------------

    public async Task<Expense?> GetAsync(int id)
        => await db.Expenses.AsNoTracking().Include(e => e.Currency).FirstOrDefaultAsync(e => e.Id == id);

    private IQueryable<Expense> Filtered(ExpenseFilter filter)
    {
        var query = db.Expenses.AsNoTracking().Include(e => e.Currency).AsQueryable();
        if (filter.FromUtc is { } from) query = query.Where(e => e.ExpenseDate >= from);
        if (filter.ToUtc is { } to) query = query.Where(e => e.ExpenseDate <= to);
        if (!string.IsNullOrWhiteSpace(filter.Category)) query = query.Where(e => e.Category == filter.Category);
        if (filter.Status is { } status) query = query.Where(e => e.Status == status);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var q = filter.Search.Trim().ToLower();
            var number = q.StartsWith("exp-") && int.TryParse(q[4..], out var n) ? n : (int?)null;
            query = query.Where(e => e.Category.ToLower().Contains(q) || (e.Payee != null && e.Payee.ToLower().Contains(q))
                || (e.Reference != null && e.Reference.ToLower().Contains(q)) || (e.Notes != null && e.Notes.ToLower().Contains(q))
                || (number != null && e.Id == number));
        }
        return query;
    }

    public async Task<(List<Expense> Rows, int Total)> SearchAsync(ExpenseFilter filter, string? sort, bool descending, int skip, int take)
    {
        var query = Filtered(filter);
        var total = await query.CountAsync();
        // SQLite cannot order by decimal; amounts are sorted in memory (a shop's expenses are a few hundred rows a year).
        var rows = await query.ToListAsync();
        IEnumerable<Expense> ordered = (sort?.ToLowerInvariant()) switch
        {
            "amount" => descending ? rows.OrderByDescending(e => e.Amount) : rows.OrderBy(e => e.Amount),
            "category" => descending ? rows.OrderByDescending(e => e.Category) : rows.OrderBy(e => e.Category),
            "payee" => descending ? rows.OrderByDescending(e => e.Payee) : rows.OrderBy(e => e.Payee),
            _ => descending ? rows.OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id) : rows.OrderBy(e => e.ExpenseDate).ThenBy(e => e.Id),
        };
        return (ordered.Skip(skip).Take(take).ToList(), total);
    }

    public async Task<ExpenseSummary> SummaryAsync(ExpenseFilter filter)
    {
        var rows = await Filtered(filter with { Status = null }).ToListAsync();
        var recorded = rows.Where(e => e.Status == ExpenseStatus.Recorded).ToList();

        // Largest first by what each is worth in the shop's main currency: 2,500,000 LBP of internet is not bigger than $600 of rent.
        var mainCurrencyId = await conversion.GetSystemDefaultCurrencyIdAsync();
        var categories = new List<(ExpenseCategoryTotal Total, decimal InMain)>();
        foreach (var g in recorded.GroupBy(e => (e.Category, e.CurrencyId)))
        {
            var total = new ExpenseCategoryTotal(g.Key.Category, g.Key.CurrencyId, g.First().Currency.Notation, g.Count(), g.Sum(e => e.Amount));
            categories.Add((total, await conversion.ConvertAmountAsync(total.Total, g.Key.CurrencyId, mainCurrencyId)));
        }

        return new ExpenseSummary(
            recorded.Count,
            rows.Count - recorded.Count,
            recorded.GroupBy(e => e.CurrencyId)
                .Select(g => new ExpenseCurrencyTotal(g.Key, g.First().Currency.Code, g.First().Currency.Notation, g.Sum(e => e.Amount), g.Sum(e => e.VatAmount)))
                .OrderBy(t => t.CurrencyCode, StringComparer.Ordinal).ToList(),
            categories.OrderByDescending(c => c.InMain).Select(c => c.Total).ToList());
    }

    public async Task<IReadOnlyList<string>> CategoriesAsync()
    {
        var used = await db.Expenses.AsNoTracking()
            .GroupBy(e => e.Category)
            .Select(g => new { Category = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .Select(g => g.Category)
            .ToListAsync();
        return UsualCategories.Concat(used.Where(u => !UsualCategories.Contains(u, StringComparer.OrdinalIgnoreCase))).ToList();
    }

    public async Task<Dictionary<int, string>> UserNamesAsync(IEnumerable<int> userIds)
    {
        var ids = userIds.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace($"{u.FirstName} {u.LastName}".Trim()) ? u.Username : $"{u.FirstName} {u.LastName}".Trim());
    }

    private static string? Clean(string? text, int max)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }
}
