using Core.Entities.Base;
using Core.Entities.Users;
using Core.Enum;

namespace Core.Entities.Products;

/// <summary>
/// One entry in a supplier's debt ledger. Amount is signed: positive increases what the
/// business owes the supplier (e.g. goods taken on credit), negative decreases it (a payment
/// to the supplier, or the supplier owing the business). Supplier.Balance is a running total
/// kept in sync with this ledger so it can be displayed without summing every transaction.
/// </summary>
public class SupplierDebtTransaction : BaseEntity, IEntityBase<int>
{
    public int SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>Always in the supplier's own currency, like <see cref="Supplier.Balance"/>.</summary>
    public decimal Amount { get; set; }
    public SupplierDebtTransactionType Type { get; set; }
    public string? Note { get; set; }

    /// <summary>The currency the money was really paid in, when it was not the supplier's (paid in LBP, supplier in USD); null = the supplier's.</summary>
    public int? CurrencyId { get; set; }

    /// <summary>The amount in <see cref="CurrencyId"/>, same sign as <see cref="Amount"/>; null when <see cref="CurrencyId"/> is.</summary>
    public decimal? CurrencyAmount { get; set; }

    /// <summary>The payment voucher this row is the payment (or the cancelled payment) of.</summary>
    public int? VoucherId { get; set; }

    public SupplierDebtTransaction(int supplierId, int userId, decimal amount, SupplierDebtTransactionType type, string? note = null)
    {
        if (amount == 0)
            throw new ArgumentException("Amount cannot be zero.", nameof(amount));

        SupplierId = supplierId;
        UserId = userId;
        Amount = amount;
        Type = type;
        Note = note;
    }

    // Parameterless constructor for EF Core
    private SupplierDebtTransaction() { }
}
