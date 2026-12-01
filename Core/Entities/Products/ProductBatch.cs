using System.ComponentModel.DataAnnotations;
using Core.Entities.Base;

namespace Core.Entities.Products;

/// <summary>
/// Units of a product that expire on the same day: "20 bottles until 10 March", "30 more until 2 May". A product's stock is its dated batches
/// plus whatever has no date; the batches never add up to more than the stock (selling takes from the batch that expires first). A batch
/// stays at 0 once it is used up, so the report can still say where units went.
/// </summary>
public class ProductBatch : BaseEntity, IEntityBase<int>
{
    public int ProductId { get; set; }

    public Product Product { get; set; } = null!;

    /// <summary>The last day the units may be sold (local date, no time).</summary>
    public DateTime ExpiryDate { get; set; }

    /// <summary>Units left in this batch.</summary>
    public decimal Quantity { get; set; }

    /// <summary>Units the batch started with.</summary>
    public decimal InitialQuantity { get; set; }

    /// <summary>The supplier purchase the units came with, when they did.</summary>
    public int? PurchaseId { get; set; }

    [StringLength(200)]
    public string? Note { get; set; }
}

/// <summary>Which batches a sale took its units from, so a cancelled sale puts them back where they were.</summary>
public class ProductBatchAllocation : BaseEntity, IEntityBase<int>
{
    public int BatchId { get; set; }

    public ProductBatch Batch { get; set; } = null!;

    public int OrderId { get; set; }

    public int ProductId { get; set; }

    public decimal Quantity { get; set; }
}
