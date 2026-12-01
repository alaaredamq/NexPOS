using System.ComponentModel.DataAnnotations;
using Core.Entities.Base;
using Core.Entities.Finance;
using Core.Entities.Sales;

namespace Core.Entities.Products;

public enum DonationStatus
{
    Recorded = 0,
    /// <summary>Taken back (entered by mistake): its units went back into stock.</summary>
    Cancelled = 1,
}

/// <summary>What was given.</summary>
public enum DonationKind
{
    /// <summary>Products out of stock (the <see cref="Donation.Items"/>).</summary>
    Goods = 0,

    /// <summary>An amount of money (<see cref="Donation.Amount"/> in <see cref="Donation.CurrencyId"/>); no stock moves.</summary>
    Money = 1,
}

/// <summary>
/// What the shop gives away: goods (stock goes out with no sale and no money, so it is not in the sales, the VAT or the drawer; each line
/// keeps what the goods cost, so the shop knows the value it gave) or an amount of money (taken from the drawer or the Whish wallet, or
/// recorded only).
/// </summary>
public class Donation : BaseEntity, IEntityBase<int>
{
    /// <summary>The day the goods were given (UTC instant; shown as a local day).</summary>
    public DateTime DonationDate { get; set; }

    /// <summary>Who received them (a family, an association ...).</summary>
    [StringLength(150)]
    public string? Recipient { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }

    public DonationKind Kind { get; set; } = DonationKind.Goods;

    /// <summary>What the goods cost, or the money given, in the shop's main currency at the day's rates.</summary>
    public decimal TotalCost { get; set; }

    /// <summary>The money given, in <see cref="CurrencyId"/> (<see cref="DonationKind.Money"/> only).</summary>
    public decimal? Amount { get; set; }

    public int? CurrencyId { get; set; }

    public Currency? Currency { get; set; }

    /// <summary>Where the money came from (<see cref="DonationKind.Money"/> only).</summary>
    public ExpensePaidFrom? PaidFrom { get; set; }

    /// <summary>The cash drop that took the money out of the drawer (<see cref="ExpensePaidFrom.Drawer"/>).</summary>
    public int? CashDropId { get; set; }

    /// <summary>The Whish wallet row of the payment (<see cref="ExpensePaidFrom.Whish"/>).</summary>
    public int? WalletTransactionId { get; set; }

    public int UserId { get; set; }

    public DonationStatus Status { get; set; } = DonationStatus.Recorded;

    public DateTime? CancelledAt { get; set; }

    [StringLength(500)]
    public string? CancelReason { get; set; }

    public ICollection<DonationItem> Items { get; set; } = new List<DonationItem>();

    public string Number => FormatNumber(Id);

    public static string FormatNumber(int id) => $"DON-{id:D6}";
}

public class DonationItem : BaseEntity, IEntityBase<int>
{
    public int DonationId { get; set; }

    public Donation Donation { get; set; } = null!;

    public int ProductId { get; set; }

    [StringLength(200)]
    public string ProductName { get; set; } = null!;

    [StringLength(100)]
    public string? Barcode { get; set; }

    [StringLength(50)]
    public string? Unit { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>The product's cost price at the time, converted to the main currency (null when it had none).</summary>
    public decimal? UnitCost { get; set; }
}
