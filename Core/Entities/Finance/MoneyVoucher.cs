using Core.Entities.Base;
using Core.Entities.Products;
using Core.Entities.Sales;
using Core.Entities.Users;

namespace Core.Entities.Finance;

/// <summary>Which paper a voucher is.</summary>
public enum VoucherKind
{
    /// <summary>Receipt voucher (سند قبض): money a customer paid towards what they owe. Numbered RV-000001.</summary>
    Receipt = 1,

    /// <summary>Payment voucher (سند صرف): money paid to a supplier towards what the shop owes. Numbered PV-000001.</summary>
    Payment = 2,
}

/// <summary>How the money of a voucher moved.</summary>
public enum VoucherMethod
{
    /// <summary>Notes into or out of the cash drawer of whoever records it (their drawer must be open).</summary>
    Cash = 0,

    /// <summary>The shop's Whish wallet.</summary>
    Whish = 1,

    Card = 2,

    /// <summary>A bank transfer.</summary>
    Bank = 3,

    Cheque = 4,

    Other = 5,
}

/// <summary>
/// A payment collected from a customer or paid to a supplier, on its own numbered paper. Saving one lowers the account balance (a
/// ledger row of type Payment) and moves the money in the same transaction: cash through the drawer, Whish through the wallet; the
/// other methods are recorded only. Cancelling puts the balance and the money back; the voucher and its number stay.
/// </summary>
public class MoneyVoucher : BaseEntity, IEntityBase<int>
{
    public VoucherKind Kind { get; set; }

    /// <summary>1, 2, 3 ... for each kind on its own, with no gaps: the number on the paper.</summary>
    public int Sequence { get; set; }

    /// <summary>When the money moved (UTC).</summary>
    public DateTime VoucherDate { get; set; }

    /// <summary>Set for a receipt voucher.</summary>
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    /// <summary>Set for a payment voucher.</summary>
    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    /// <summary>What was handed over, in <see cref="CurrencyId"/>.</summary>
    public decimal Amount { get; set; }

    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = null!;

    /// <summary>
    /// What it took off the account, in the account's currency: the shop's main currency for a customer, the supplier's own currency
    /// for a supplier. Equal to <see cref="Amount"/> when the two currencies are the same.
    /// </summary>
    public decimal AccountAmount { get; set; }

    /// <summary>Lebanese pounds for one unit of <see cref="CurrencyId"/> on the day, for the books in LBP; null when there is no LBP currency.</summary>
    public decimal? LbpRate { get; set; }

    public VoucherMethod Method { get; set; }

    /// <summary>A cheque number, a transfer or Whish reference.</summary>
    public string? Reference { get; set; }

    public string? Notes { get; set; }

    /// <summary>The cash drop of a cash voucher (negative for money that came in).</summary>
    public int? CashDropId { get; set; }

    /// <summary>The wallet row of a Whish voucher.</summary>
    public int? WalletTransactionId { get; set; }

    /// <summary>The customer or supplier ledger row that lowered the balance.</summary>
    public int LedgerEntryId { get; set; }

    /// <summary>Who recorded it.</summary>
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public bool IsCancelled { get; set; }
    public DateTime? CancelledAt { get; set; }
    public int? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }

    public string Number => FormatNumber(Kind, Sequence);

    public static string Prefix(VoucherKind kind) => kind == VoucherKind.Receipt ? "RV" : "PV";

    public static string FormatNumber(VoucherKind kind, int sequence) => $"{Prefix(kind)}-{sequence:D6}";
}
