using System.ComponentModel.DataAnnotations;
using Core.Entities.Base;

namespace Core.Entities.Products;

public enum DonationStatus
{
    Recorded = 0,
    /// <summary>Taken back (entered by mistake): its units went back into stock.</summary>
    Cancelled = 1,
}

/// <summary>
/// Goods the shop gives away: stock goes out with no sale and no money, so it is not in the sales, the VAT or the drawer. Each line keeps
/// what the goods cost, so the shop knows the value it gave.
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

    /// <summary>What the goods cost, in the shop's main currency at the day's rates.</summary>
    public decimal TotalCost { get; set; }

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
