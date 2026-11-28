using System.Globalization;
using System.Text;
using Application.IServices.Finance;
using Core.Entities.Finance;
using Core.Time;
using Web.Api.Expenses.Contracts;
using Web.Api.Infrastructure;
using Web.Api.Reports;

namespace Web.Api.Expenses;

public interface IExpenseApiService
{
    Task<PagedResult<ExpenseDto>> ListAsync(PagedQuery query, ExpenseListQuery filter);

    Task<ExpenseSummaryDto> SummaryAsync(PagedQuery query, ExpenseListQuery filter);

    Task<ExpenseOptionsDto> OptionsAsync();

    Task<ExpenseDto?> GetAsync(int id);

    /// <summary>Throws <see cref="ExpenseRuleException"/>.</summary>
    Task<ExpenseDto> CreateAsync(ExpenseRequest request, int userId);

    /// <summary>Null when not found. Throws <see cref="ExpenseRuleException"/>.</summary>
    Task<ExpenseDto?> CancelAsync(int id, int userId, string? reason);

    Task<byte[]> ExportAsync(PagedQuery query, ExpenseListQuery filter);
}

/// <summary>Maps the expense service to the API.</summary>
public sealed class ExpenseApiService(IExpenseService expenses, Application.IServices.Base.ICurrencyService currencyService, Application.IServices.Sales.IWalletService wallets) : IExpenseApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<PagedResult<ExpenseDto>> ListAsync(PagedQuery query, ExpenseListQuery filter)
    {
        var descending = query.Descending || string.IsNullOrEmpty(query.Sort) && string.IsNullOrEmpty(query.Dir);
        var (rows, total) = await expenses.SearchAsync(ToFilter(query, filter), query.Sort, descending, query.Skip, query.PageSize);
        var people = await expenses.UserNamesAsync(rows.SelectMany(PeopleOf));
        return PagedResult<ExpenseDto>.Of(rows.Select(e => ToDto(e, people)).ToList(), total, query);
    }

    public async Task<ExpenseSummaryDto> SummaryAsync(PagedQuery query, ExpenseListQuery filter)
    {
        var s = await expenses.SummaryAsync(ToFilter(query, filter));
        return new ExpenseSummaryDto
        {
            Count = s.Count,
            CancelledCount = s.CancelledCount,
            Totals = s.Totals.Select(t => new ExpenseCurrencyTotalDto { CurrencyCode = t.CurrencyCode, CurrencyNotation = t.CurrencyNotation, Total = t.Total, Vat = t.Vat }).ToList(),
            Categories = s.Categories.Select(c => new ExpenseCategoryTotalDto { Category = c.Category, CurrencyNotation = c.CurrencyNotation, Count = c.Count, Total = c.Total }).ToList(),
        };
    }

    public async Task<ExpenseOptionsDto> OptionsAsync()
    {
        var currencies = (await currencyService.GetAllAsync()).Where(c => c.IsActive).OrderByDescending(c => c.IsDefault).ThenBy(c => c.Code).ToList();
        return new ExpenseOptionsDto
        {
            Categories = await expenses.CategoriesAsync(),
            Currencies = currencies.Select(c => new ExpenseCurrencyOptionDto { Id = c.Id, Code = c.Code, Notation = c.Notation }).ToList(),
            DefaultCurrencyId = currencies.FirstOrDefault(c => c.IsDefault)?.Id ?? currencies.FirstOrDefault()?.Id ?? 1,
            HasWhishWallet = (await wallets.GetAllAsync()).Any(w => w.Provider == Core.Entities.Sales.WalletProvider.Whish && w.IsActive),
        };
    }

    public async Task<ExpenseDto?> GetAsync(int id)
        => await expenses.GetAsync(id) is { } e ? ToDto(e, await expenses.UserNamesAsync(PeopleOf(e))) : null;

    public async Task<ExpenseDto> CreateAsync(ExpenseRequest request, int userId)
    {
        var created = await expenses.CreateAsync(new NewExpense(
            request.ExpenseDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Now.Date,
            request.Category,
            request.Payee,
            request.Reference,
            request.Notes,
            request.Amount,
            request.CurrencyId,
            request.VatAmount,
            request.PayeeVatNumber,
            Enum.Parse<ExpensePaidFrom>(request.PaidFrom, ignoreCase: true)), userId);
        return ToDto(created, await expenses.UserNamesAsync(PeopleOf(created)));
    }

    public async Task<ExpenseDto?> CancelAsync(int id, int userId, string? reason)
        => await expenses.CancelAsync(id, userId, reason) is { } e ? ToDto(e, await expenses.UserNamesAsync(PeopleOf(e))) : null;

    public async Task<byte[]> ExportAsync(PagedQuery query, ExpenseListQuery filter)
    {
        var (rows, _) = await expenses.SearchAsync(ToFilter(query, filter), query.Sort, query.Descending || string.IsNullOrEmpty(query.Sort), 0, int.MaxValue);
        var csv = new StringBuilder();
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(CsvCell.Quote))).Append("\r\n");
        Row("Number", "Date", "Category", "Payee", "Bill number", "Currency", "Amount", "VAT", "Payee VAT number", "Paid from", "Status", "Notes");
        foreach (var e in rows)
        {
            Row(e.Number, e.ExpenseDate.UtcToLocal().ToString("yyyy-MM-dd", Inv), e.Category, e.Payee ?? "", e.Reference ?? "", e.Currency.Code,
                e.Amount.ToString("0.##", Inv), e.VatAmount.ToString("0.##", Inv), e.PayeeVatNumber ?? "", PaidFromName(e.PaidFrom),
                StatusName(e.Status), e.Notes ?? "");
        }
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    private static ExpenseFilter ToFilter(PagedQuery query, ExpenseListQuery filter)
    {
        DateTime? from = null, to = null;
        if (filter.From is not null || filter.To is not null)
        {
            var start = filter.From?.ToDateTime(TimeOnly.MinValue) ?? new DateTime(2000, 1, 1);
            var end = filter.To?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Now.Date.AddYears(1);
            (from, to) = AppTime.LocalDayRangeToUtc(start, end);
        }
        ExpenseStatus? status = filter.Status?.ToLowerInvariant() switch
        {
            "recorded" => ExpenseStatus.Recorded,
            "cancelled" => ExpenseStatus.Cancelled,
            _ => null,
        };
        return new ExpenseFilter(query.Q, string.IsNullOrWhiteSpace(filter.Category) ? null : filter.Category.Trim(), status, from, to);
    }

    private static IEnumerable<int> PeopleOf(Expense e) => e.CancelledByUserId is { } c ? [e.UserId, c] : [e.UserId];

    private static string PaidFromName(ExpensePaidFrom from) => from.ToString().ToLowerInvariant();

    private static string StatusName(ExpenseStatus status) => status == ExpenseStatus.Cancelled ? "cancelled" : "recorded";

    private static ExpenseDto ToDto(Expense e, Dictionary<int, string> people) => new()
    {
        Id = e.Id,
        Number = e.Number,
        ExpenseDate = e.ExpenseDate,
        Category = e.Category,
        Payee = e.Payee,
        Reference = e.Reference,
        Notes = e.Notes,
        Amount = e.Amount,
        CurrencyId = e.CurrencyId,
        CurrencyCode = e.Currency.Code,
        CurrencyNotation = e.Currency.Notation,
        VatAmount = e.VatAmount,
        PayeeVatNumber = e.PayeeVatNumber,
        PaidFrom = PaidFromName(e.PaidFrom),
        Status = StatusName(e.Status),
        CreatedBy = people.GetValueOrDefault(e.UserId),
        CancelledAt = e.CancelledAt,
        CancelledBy = e.CancelledByUserId is { } c ? people.GetValueOrDefault(c) : null,
        CancelReason = e.CancelReason,
    };
}
