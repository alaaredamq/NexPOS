using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Statements;

/// <summary>
/// One line of a statement. <see cref="Amount"/> is signed the way the ledger is: positive adds to what is owed (a sale on account, goods
/// bought on credit), negative takes off it (a payment, a reversal). <see cref="Balance"/> is the running balance after this line.
/// </summary>
/// <param name="Kind">The ledger type: Sale, Payment, PaymentCancelled, ManualAdjustment, SaleReversal, SaleTransfer, SaleReturn (customers);
/// Purchase, Payment, PaymentCancelled, ManualAdjustment (suppliers).</param>
/// <param name="Reference">The receipt number of the sale a customer line belongs to, when there is one.</param>
public sealed record StatementEntry(int Id, DateTime AtUtc, string Kind, string? Reference, string? Note, int? OrderId, decimal Amount, decimal Balance);

/// <summary>
/// A statement of account: what a customer owed the shop (or the shop owed a supplier) at the start of a period, every movement in the
/// period with the balance after it, and what was owed at its end. Money is in the account's currency: the shop's default currency for a
/// customer, the supplier's own currency for a supplier.
/// </summary>
/// <param name="From">First day (local); null = from the first entry, so the opening balance is only what the ledger cannot explain.</param>
/// <param name="To">Last day (local), included.</param>
/// <param name="Increases">The sum of the positive lines in the period (charged / bought).</param>
/// <param name="Decreases">The sum of the negative lines in the period, as a positive number (paid / taken off).</param>
public sealed record AccountStatement(
    int PartyId,
    string Name,
    string? Phone,
    string? Address,
    int? CurrencyId,
    DateOnly? From,
    DateOnly To,
    decimal Opening,
    IReadOnlyList<StatementEntry> Entries,
    decimal Increases,
    decimal Decreases,
    decimal Closing,
    decimal BalanceNow);

public interface IAccountStatementService
{
    /// <summary>Null when there is no such customer.</summary>
    Task<AccountStatement?> ForCustomerAsync(int customerId, DateOnly? from, DateOnly to);

    /// <summary>Null when there is no such supplier.</summary>
    Task<AccountStatement?> ForSupplierAsync(int supplierId, DateOnly? from, DateOnly to);
}

public sealed class AccountStatementService : IAccountStatementService
{
    private readonly ErpDbContext _db;

    public AccountStatementService(ErpDbContext db) => _db = db;

    public async Task<AccountStatement?> ForCustomerAsync(int customerId, DateOnly? from, DateOnly to)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId);
        if (customer is null) return null;

        var ledger = await _db.CustomerDebtTransactions.AsNoTracking()
            .Where(t => t.CustomerId == customerId)
            .Select(t => new Row(t.Id, t.CreatedAt, t.Type.ToString(), t.Note, t.OrderId, t.Amount))
            .ToListAsync();

        // A sale line names its receipt (the newest one of the order, as everywhere else), so the customer can match it to their paper.
        var orderIds = ledger.Where(r => r.OrderId is not null).Select(r => r.OrderId!.Value).Distinct().ToList();
        var receipts = orderIds.Count == 0
            ? new Dictionary<int, string>()
            : (await _db.Receipts.AsNoTracking()
                    .Where(r => orderIds.Contains(r.OrderId) && !r.IsDeleted)
                    .Select(r => new { r.OrderId, r.Id, r.ReceiptNumber })
                    .ToListAsync())
                .GroupBy(r => r.OrderId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Id).First().ReceiptNumber);

        var defaultCurrencyId = await _db.Currencies.AsNoTracking().Where(c => c.IsDefault).Select(c => (int?)c.Id).FirstOrDefaultAsync();
        var name = $"{customer.FirstName} {customer.LastName}".Trim();
        return Build(customer.Id, name, customer.PhoneNumber, Address(customer.Address, customer.City), defaultCurrencyId,
            customer.Balance, ledger, from, to, r => r.OrderId is { } id ? receipts.GetValueOrDefault(id) : null);
    }

    public async Task<AccountStatement?> ForSupplierAsync(int supplierId, DateOnly? from, DateOnly to)
    {
        var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted);
        if (supplier is null) return null;

        var ledger = await _db.SupplierDebtTransactions.AsNoTracking()
            .Where(t => t.SupplierId == supplierId)
            .Select(t => new Row(t.Id, t.CreatedAt, t.Type.ToString(), t.Note, null, t.Amount))
            .ToListAsync();

        return Build(supplier.Id, supplier.Name, supplier.Phone, Address(supplier.Address, supplier.City), supplier.CurrencyId,
            supplier.Balance, ledger, from, to, _ => null);
    }

    private sealed record Row(int Id, DateTime AtUtc, string Kind, string? Note, int? OrderId, decimal Amount);

    /// <summary>
    /// The balance kept on the account is the truth; the ledger explains it. Whatever the ledger does not explain (a balance set before the
    /// ledger existed, demo data) is counted as owed before the first entry, so the statement always ends on the balance the account shows.
    /// </summary>
    private static AccountStatement Build(int id, string name, string? phone, string? address, int? currencyId, decimal balanceNow,
        List<Row> ledger, DateOnly? from, DateOnly to, Func<Row, string?> reference)
    {
        var ordered = ledger.OrderBy(r => r.AtUtc).ThenBy(r => r.Id).ToList();
        var unexplained = balanceNow - ordered.Sum(r => r.Amount);

        var (fromUtc, toUtc) = AppTime.LocalDayRangeToUtc((from ?? to).ToDateTime(TimeOnly.MinValue), to.ToDateTime(TimeOnly.MinValue));
        var before = from is null ? [] : ordered.Where(r => r.AtUtc < fromUtc);
        var inPeriod = ordered.Where(r => (from is null || r.AtUtc >= fromUtc) && r.AtUtc <= toUtc).ToList();

        var opening = unexplained + before.Sum(r => r.Amount);
        var running = opening;
        var entries = new List<StatementEntry>(inPeriod.Count);
        foreach (var row in inPeriod)
        {
            running += row.Amount;
            entries.Add(new StatementEntry(row.Id, row.AtUtc, row.Kind, reference(row), row.Note, row.OrderId, row.Amount, running));
        }

        return new AccountStatement(id, name, Clean(phone), address, currencyId, from, to, opening, entries,
            inPeriod.Where(r => r.Amount > 0).Sum(r => r.Amount),
            -inPeriod.Where(r => r.Amount < 0).Sum(r => r.Amount),
            running,
            balanceNow);
    }

    private static string? Address(string? street, string? city)
    {
        var text = string.Join(", ", new[] { street, city }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        return text.Length == 0 ? null : text;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
