using Core.Entities.Base;
using Core.Entities.Products;

namespace Core.Entities.Purchasing;

/// <summary>One product on a purchase. Name, barcode and unit are copied so the paper still reads right after the product is renamed or deleted.</summary>
public class PurchaseItem : BaseEntity, IEntityBase<int>
{
    public int PurchaseId { get; set; }
    public Purchase Purchase { get; set; } = null!;

    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    public string ProductName { get; set; } = null!;
    public string? Barcode { get; set; }
    public string? Unit { get; set; }

    /// <summary>In the product's unit (pieces, kg, litres).</summary>
    public decimal Quantity { get; set; }

    /// <summary>Per unit, in the purchase's (supplier's) currency.</summary>
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }

    /// <summary>True when this line also set the product's cost price (converted to the product's currency).</summary>
    public bool UpdatedCostPrice { get; set; }

    /// <summary>The line's VAT as bought (the product's, or its category's); null when the purchase has no VAT.</summary>
    public Core.Enum.VatTreatment? VatTreatment { get; set; }

    /// <summary>The VAT rate as a fraction (0.11), 0 for zero-rated and exempt lines.</summary>
    public decimal TaxRate { get; set; }

    /// <summary>The line's share of <see cref="Purchase.VatAmount"/>, rounded to cents.</summary>
    public decimal VatAmount { get; set; }

    /// <summary>The day these units expire, when the supplier's goods have one (they then make an expiry batch of the product).</summary>
    public DateTime? ExpiryDate { get; set; }
}
