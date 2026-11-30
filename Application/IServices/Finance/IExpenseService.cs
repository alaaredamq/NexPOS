using Core.Entities.Finance;

namespace Application.IServices.Finance;

/// <param name="Day">The local day it was paid (time of day is ignored); not in the future.</param>
/// <param name="Amount">What was paid, VAT included, in <paramref name="CurrencyId"/>; above zero.</param>
/// <param name="VatAmount">The VAT inside <paramref name="Amount"/> from the bill; ignored unless the shop is VAT-registered.</param>
public sealed record NewExpense(
    DateTime Day,
    string Category,
    string? Payee,
    string? Reference,
    string? Notes,
    decimal Amount,
    int CurrencyId,
    decimal VatAmount,
    string? PayeeVatNumber,
    ExpensePaidFrom PaidFrom);

/// <summary>Filter shared by the list, the tiles and the CSV. Dates are UTC bounds.</summary>
public sealed record ExpenseFilter(string? Search, string? Category, ExpenseStatus? Status, DateTime? FromUtc, DateTime? ToUtc);

public sealed record ExpenseCurrencyTotal(int CurrencyId, string CurrencyCode, string CurrencyNotation, decimal Total, decimal Vat);

public sealed record ExpenseCategoryTotal(string Category, int CurrencyId, string CurrencyNotation, int Count, decimal Total);

/// <summary>Recorded expenses only (cancelled ones are counted, not added up).</summary>
public sealed record ExpenseSummary(int Count, int CancelledCount, IReadOnlyList<ExpenseCurrencyTotal> Totals, IReadOnlyList<ExpenseCategoryTotal> Categories);

/// <summary>
/// The shop's running costs: rent, salaries, the generator ... Saving one paid from the drawer takes the cash out of the user's open
/// drawer (a cash drop); paid by Whish it adds a withdrawal to the Whish wallet; both in the same transaction as the expense.
/// </summary>
public interface IExpenseService
{
    /// <summary>Throws <see cref="ExpenseRuleException"/>.</summary>
    Task<Expense> CreateAsync(NewExpense request, int userId);

    /// <summary>Null when not found. Throws <see cref="ExpenseRuleException"/> when already cancelled. The money movement stays.</summary>
    Task<Expense?> CancelAsync(int id, int userId, string? reason);

    Task<Expense?> GetAsync(int id);

    Task<(List<Expense> Rows, int Total)> SearchAsync(ExpenseFilter filter, string? sort, bool descending, int skip, int take);

    Task<ExpenseSummary> SummaryAsync(ExpenseFilter filter);

    /// <summary>The usual categories, then the shop's own ones, most used first; each spelled once.</summary>
    Task<IReadOnlyList<string>> CategoriesAsync();

    Task<Dictionary<int, string>> UserNamesAsync(IEnumerable<int> userIds);
}

public sealed class ExpenseRuleException : InvalidOperationException
{
    public const string BadAmount = "bad_amount";
    public const string BadVat = "bad_vat";
    public const string CategoryRequired = "category_required";
    public const string FutureDate = "future_date";
    public const string UnknownCurrency = "unknown_currency";
    public const string DrawerNotOpen = "drawer_not_open";
    public const string NoWhishWallet = "no_whish_wallet";
    public const string AlreadyCancelled = "already_cancelled";

    public ExpenseRuleException(string code, string message) : base(message) => Code = code;

    public string Code { get; }
}
