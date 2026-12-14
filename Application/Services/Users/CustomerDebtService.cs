using Application.IServices.Users;
using Core.Entities.Users;
using Core.Auditing;
using Core.Enum;
using Core.IRepositories.Users;

namespace Application.Services.Users;

/// <summary>
/// The customer debt ledger. Every amount, and <see cref="Customer.Balance"/>, is in the shop's main currency: a sale or payment in
/// another currency is converted when it is recorded, and the row keeps the original currency and amount beside it.
/// </summary>
public class CustomerDebtService : ICustomerDebtService
{
    private readonly ICustomerDebtTransactionRepository _transactionRepo;
    private readonly ICustomerRepository _customerRepo;
    private readonly Core.Auditing.IAuditTrail? _audit;

    public CustomerDebtService(ICustomerDebtTransactionRepository transactionRepo, ICustomerRepository customerRepo, Core.Auditing.IAuditTrail? audit = null)
    {
        _transactionRepo = transactionRepo;
        _customerRepo = customerRepo;
        _audit = audit;
    }

    public async Task<List<CustomerDebtTransaction>> GetTransactionsAsync(int customerId)
        => await _transactionRepo.GetByCustomerIdAsync(customerId);

    public async Task<CustomerDebtTransaction> AddManualTransactionAsync(int customerId, int userId, decimal signedAmount, string? note)
    {
        var entry = await AddTransactionAsync(customerId, userId, signedAmount, CustomerDebtTransactionType.ManualAdjustment, note, orderId: null, null, null);
        // A correction changes what is owed without money moving: always on the audit trail, with who, how much and why.
        _audit?.LogBusiness(Core.Auditing.AuditActions.DebtAdjusted,
            $"Customer {customerId} balance corrected by {signedAmount:+0.##;-0.##}: {note}", nameof(CustomerDebtTransaction),
            entityId: entry.Id, details: new { customerId, signedAmount, note });
        return entry;
    }

    public async Task<CustomerDebtTransaction> AddSaleTransactionAsync(int customerId, int userId, int orderId, decimal amount,
        int? currencyId = null, decimal? currencyAmount = null)
    {
        if (amount <= 0)
            throw new ArgumentException("Sale amount must be greater than zero.", nameof(amount));

        return await AddTransactionAsync(customerId, userId, amount, CustomerDebtTransactionType.Sale, note: null, orderId,
            currencyAmount is null ? null : currencyId, currencyId is null ? null : currencyAmount);
    }

    public async Task<decimal> ReverseSaleAsync(int orderId, int userId, string? note = null)
    {
        var open = await FindOpenSaleAsync(orderId);
        if (open == null)
            return 0m;

        await AddTransactionAsync(open.Value.HolderId, userId, -open.Value.Sale.Amount, CustomerDebtTransactionType.SaleReversal, note, orderId,
            open.Value.Sale.CurrencyId, -open.Value.Sale.CurrencyAmount);
        return open.Value.Sale.Amount;
    }

    public async Task<decimal> MoveSaleAsync(int orderId, int newCustomerId, int userId, string? note = null)
    {
        var open = await FindOpenSaleAsync(orderId);
        if (open == null || open.Value.HolderId == newCustomerId)
            return 0m;

        var sale = open.Value.Sale;
        await AddTransactionAsync(open.Value.HolderId, userId, -sale.Amount, CustomerDebtTransactionType.SaleTransfer, note, orderId, sale.CurrencyId, -sale.CurrencyAmount);
        await AddTransactionAsync(newCustomerId, userId, sale.Amount, CustomerDebtTransactionType.SaleTransfer, note, orderId, sale.CurrencyId, sale.CurrencyAmount);
        return sale.Amount;
    }

    /// <summary>The order's debt that is still on somebody's account: who holds it (the sale's customer, or whoever it was last moved to) and its sale row. Null when it is not a debt sale or was reversed.</summary>
    private async Task<(int HolderId, CustomerDebtTransaction Sale)?> FindOpenSaleAsync(int orderId)
    {
        var entries = (await _transactionRepo.GetByOrderIdAsync(orderId)).OrderBy(t => t.Id).ToList();
        var sale = entries.FirstOrDefault(t => t.Type == CustomerDebtTransactionType.Sale);
        if (sale == null || entries.Any(t => t.Type == CustomerDebtTransactionType.SaleReversal))
            return null;

        var holder = entries.LastOrDefault(t => t.Type == CustomerDebtTransactionType.SaleTransfer && t.Amount > 0)?.CustomerId ?? sale.CustomerId;
        return (holder, sale);
    }

    private async Task<CustomerDebtTransaction> AddTransactionAsync(int customerId, int userId, decimal signedAmount, CustomerDebtTransactionType type, string? note, int? orderId,
        int? currencyId, decimal? currencyAmount)
    {
        var customer = await _customerRepo.GetByIdAsync(customerId);

        var transaction = new CustomerDebtTransaction(customerId, userId, signedAmount, type, note, orderId)
        {
            CurrencyId = currencyAmount is null ? null : currencyId,
            CurrencyAmount = currencyId is null ? null : currencyAmount,
        };
        await _transactionRepo.SaveAsync(transaction);

        customer.Balance += signedAmount;
        await _customerRepo.SaveAsync(customer);

        return transaction;
    }
}
