using Core.Entities.Base;

namespace Core.Entities.Products;

public class ProductCategory: BaseEntity, IEntityBase<int>
{
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public bool IsActive { get; set; }

    /// <summary>The VAT of the category's products, unless a product sets its own (<see cref="Product.VatTreatment"/>).</summary>
    public Core.Enum.VatTreatment VatTreatment { get; set; } = Core.Enum.VatTreatment.Standard;

    #region Navigation Properties

    public ICollection<Product> Products { get; set; } = new List<Product>();

    #endregion

    #region Constructors

    public ProductCategory(string name, string? description = null)
    {
        Name = name;
        Description = description;
        IsActive = true;
    }

    #endregion
}