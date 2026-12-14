using Application.IServices.Base;
using Core.Entities.Users;

namespace Application.IServices.Users;

public interface ICustomerDebtService : IBaseService
{
    Task<List<CustomerDebtTransaction>> GetTransactionsAsync(int customerId);

    /// <summary>
    /// Records a manual debt adjustment (staff editing what a customer owes, or logging a
    /// payment). Positive amount increases what the customer owes; negative decreases it.
    /// </summary>
    Task<CustomerDebtTransaction> AddManualTransactionAsync(int customerId, int userId, decimal signedAmount, string? note);

    /// <summary>
    /// Records a POS sale placed on the customer's account. Amount must be positive - a sale
    /// always increases what the customer owes. <paramref name="amount"/> is in the shop's main
    /// currency (the balance's); a sale made in another currency also passes that currency and
    /// what it was in it, so the ledger shows the real money.
    /// </summary>
    Task<CustomerDebtTransaction> AddSaleTransactionAsync(int customerId, int userId, int orderId, decimal amount,
        int? currencyId = null, decimal? currencyAmount = null);

    /// <summary>
    /// Takes a voided/cancelled order off the customer's account: if the order was placed on debt
    /// (it has a Sale entry) and has not been reversed yet, adds the cancelling negative entry and
    /// lowers the balance. Returns the amount taken off, or 0 when the order was not a debt sale
    /// (or was already reversed), so calling it twice is harmless.
    /// </summary>
    Task<decimal> ReverseSaleAsync(int orderId, int userId, string? note = null);

    /// <summary>
    /// Moves an order placed on debt to another customer: takes the amount off whoever holds it now and puts it on
    /// <paramref name="newCustomerId"/>, as two <c>SaleTransfer</c> entries. Returns the amount moved, or 0 when the order is
    /// not an open debt sale or already sits on that customer. A later reversal takes it off the new customer.
    /// </summary>
    Task<decimal> MoveSaleAsync(int orderId, int newCustomerId, int userId, string? note = null);
}
