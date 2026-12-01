using System.ComponentModel.DataAnnotations;
using Core.Auditing;
using Core.Entities.Base;

namespace Core.Entities.Products;

/// <summary>
/// A product's picture, as the till shows it on its keys. The bytes live in the business database (their own table, never loaded with the
/// product) so a backup and a restore always bring the pictures back with the products. They are shrunk before they are kept (WebP, longest
/// side at most a few hundred pixels), so a shop with a thousand pictures adds tens of megabytes, not gigabytes.
/// <para><see cref="Product.Image"/> holds the address the picture is served at, with a version that changes on every new picture.</para>
/// </summary>
[AuditIgnoreEntity]
public class ProductImage : BaseEntity, IEntityBase<int>
{
    public int ProductId { get; set; }

    /// <summary>What the bytes are (<c>image/webp</c> normally; the upload's own type should the image library be unavailable).</summary>
    [StringLength(50)]
    public string ContentType { get; set; } = null!;

    public byte[] Content { get; set; } = [];

    public int Width { get; set; }

    public int Height { get; set; }
}
