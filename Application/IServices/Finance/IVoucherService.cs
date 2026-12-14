using Core.Entities.Finance;

namespace Application.IServices.Finance;

/// <summary>What was handed over: the amount in its own currency, how, and the paper's reference and note.</summary>
public sealed record NewVoucher(decimal Amount, int CurrencyId, VoucherMethod Method, string? Reference, string? Notes);

public sealed record VoucherFilter
{
    public VoucherKind? Kind { get; init; }
    public int? CustomerId { get; init; }
    public int? SupplierId { get; init; }
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }
    public string? Search { get; init; }
}

/// <summary>
/// Receipt vouchers (a customer paying what they owe) and payment vouchers (the shop paying a supplier). Each one lowers the account
/// and moves the money in one transaction, and gets the next number of its kind. Cancelling puts both back and keeps the voucher.
/// </summary>
public interface IVoucherService
{
    /// <summary>A customer pays towards their balance. The balance is in the main currency; money in another currency counts at today's rate.</summary>
    Task<MoneyVoucher> CollectAsync(int customerId, NewVoucher request, int userId);

    /// <summary>
    /// The shop pays a supplier. The supplier's balance is in their own currency; money in another currency is converted at the
    /// supplier's rate. <paramref name="walletId"/> picks the Whish wallet (the first active one otherwise); <paramref name="occurredAtUtc"/>
    /// backdates a Whish payment entered from the wallet page.
    /// </summary>
    Task<MoneyVoucher> PaySupplierAsync(int supplierId, NewVoucher request, int userId, int? walletId = null, DateTime? occurredAtUtc = null);

    /// <summary>Takes a voucher back: the balance and the money return; the voucher stays, marked cancelled. Null when it does not exist.</summary>
    Task<MoneyVoucher?> CancelAsync(int id, int userId, string? reason);

    Task<MoneyVoucher?> GetAsync(int id);

    Task<(List<MoneyVoucher> Rows, int Total)> SearchAsync(VoucherFilter filter, int skip, int take);

    /// <summary>The balance of the voucher's kind of account now (customer: main currency; supplier: their own currency).</summary>
    Task<decimal> AccountBalanceAsync(VoucherKind kind, int accountId);

    /// <summary>The currency the voucher's account is kept in: the main one for a customer, the supplier's own for a supplier.</summary>
    Task<Core.Entities.Sales.Currency?> AccountCurrencyAsync(MoneyVoucher voucher);
}

public sealed class VoucherRuleException : InvalidOperationException
{
    public const string BadAmount = "bad_amount";
    public const string UnknownCurrency = "unknown_currency";
    public const string AccountNotFound = "account_not_found";
    public const string DrawerNotOpen = "drawer_not_open";
    public const string NoWhishWallet = "no_whish_wallet";
    public const string AlreadyCancelled = "already_cancelled";
    public const string ReasonRequired = "reason_required";

    public VoucherRuleException(string code, string message) : base(message) => Code = code;

    public string Code { get; }
}
