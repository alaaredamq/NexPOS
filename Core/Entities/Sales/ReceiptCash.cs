using Core.Entities.Base;

namespace Core.Entities.Sales;

/// <summary>
/// The notes that changed hands for a cash sale, one row per currency: what the customer handed over and what they got back
/// ("$10 and 800,000 LBP, change 88,000 LBP"). <see cref="Net"/> is what stayed in the drawer. <see cref="ReceiptPayment"/> still holds
/// the same payment once, in the sale's currency; a sale from before this table has no rows and counts in its own currency.
/// </summary>
public class ReceiptCash : BaseEntity, IEntityBase<int>
{
    public int ReceiptId { get; set; }
    public int CurrencyId { get; set; }

    public decimal Received { get; set; }
    public decimal ChangeGiven { get; set; }

    /// <summary>Negative when change was given in a currency the customer did not pay in.</summary>
    public decimal Net => Received - ChangeGiven;

    public Receipt Receipt { get; set; } = null!;
    public Currency Currency { get; set; } = null!;
}
