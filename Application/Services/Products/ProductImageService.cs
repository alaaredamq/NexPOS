using Core.Auditing;
using Core.Entities.Products;
using Core.ICache;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Application.Services.Products;

/// <summary>Why a picture was refused (<see cref="Code"/> is the API's error code).</summary>
public sealed class ProductImageException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public interface IProductImageService
{
    /// <summary>
    /// Keeps <paramref name="content"/> as the product's picture (replacing any earlier one) and returns its new address; null for an unknown
    /// product. Throws <see cref="ProductImageException"/> for an empty, too big or unreadable file, or one that is not JPEG, PNG or WebP.
    /// </summary>
    Task<string?> SetAsync(int productId, Stream content);

    /// <summary>Removes the product's picture; false when the product does not exist.</summary>
    Task<bool> RemoveAsync(int productId);

    /// <summary>The picture's bytes and type; null when the product has none.</summary>
    Task<(byte[] Content, string ContentType)?> GetAsync(int productId);
}

/// <summary>
/// Product pictures for the till's keys (and the till's own online menu screen). An upload is recognised by its first bytes, turned upright
/// (phone photos are often stored sideways), shrunk to at most <see cref="MaxSide"/> pixels and kept as WebP in <see cref="ProductImage"/>.
/// <see cref="Product.Image"/> gets the address with a fresh version, so a browser that cached the old picture asks for the new one.
/// </summary>
public sealed class ProductImageService(ErpDbContext db, ICacheService cache, IAuditTrail audit) : IProductImageService
{
    /// <summary>Uploads larger than this are refused (the browser shrinks a picture before sending it; this only guards the server).</summary>
    public const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>Longest side kept. A key is under 300 px wide even on a large screen at 2x; this leaves room for a detail view.</summary>
    public const int MaxSide = 640;

    /// <summary>Pictures with more pixels than this are refused before decoding (a 12000 x 12000 file would take gigabytes).</summary>
    public const long MaxPixels = 40_000_000;

    private const int Quality = 82;

    /// <summary>The address <see cref="Product.Image"/> holds; the API serves it from <c>ProductsController.Image</c>.</summary>
    public static string UrlOf(int productId, DateTime version) => $"/api/v1/products/{productId}/image?v={version.Ticks:x}";

    public async Task<string?> SetAsync(int productId, Stream content)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
        if (product is null) return null;

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer);
        if (buffer.Length == 0) throw new ProductImageException("file_empty", "The file is empty.");
        if (buffer.Length > MaxBytes) throw new ProductImageException("file_too_big", "The picture is bigger than 8 MB.");

        var bytes = buffer.ToArray();
        var type = Sniff(bytes) ?? throw new ProductImageException("file_type_not_allowed", "Only JPEG, PNG and WebP pictures can be used.");
        var (data, contentType, width, height) = Shrink(bytes, type)
            ?? throw new ProductImageException("file_unreadable", "The picture could not be read.");

        var now = DateTime.UtcNow;
        var row = await db.ProductImages.FirstOrDefaultAsync(i => i.ProductId == productId);
        if (row is null)
        {
            row = new ProductImage { ProductId = productId, CreatedAt = now };
            db.ProductImages.Add(row);
        }
        row.Content = data;
        row.ContentType = contentType;
        row.Width = width;
        row.Height = height;
        row.UpdatedAt = now;

        product.Image = UrlOf(productId, now);
        product.UpdatedAt = now;
        await db.SaveChangesAsync();
        await cache.ClearPOSCachesAsync();

        audit.LogBusiness(AuditActions.ProductPictureSet, $"Picture set for product '{product.Name}'", "Product",
            entityId: productId, entityLabel: product.Name, details: new { sizeBytes = data.Length, width, height });
        return product.Image;
    }

    public async Task<bool> RemoveAsync(int productId)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
        if (product is null) return false;

        var hadPicture = product.Image is not null;
        await db.ProductImages.Where(i => i.ProductId == productId).ExecuteDeleteAsync();
        if (hadPicture)
        {
            product.Image = null;
            product.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await cache.ClearPOSCachesAsync();
            audit.LogBusiness(AuditActions.ProductPictureRemoved, $"Picture removed from product '{product.Name}'", "Product",
                entityId: productId, entityLabel: product.Name);
        }
        return true;
    }

    public async Task<(byte[] Content, string ContentType)?> GetAsync(int productId)
    {
        var row = await db.ProductImages.AsNoTracking()
            .Where(i => i.ProductId == productId)
            .Select(i => new { i.Content, i.ContentType })
            .FirstOrDefaultAsync();
        return row is null ? null : (row.Content, row.ContentType);
    }

    /// <summary>The image type from its first bytes, or null when it is not JPEG, PNG or WebP.</summary>
    internal static string? Sniff(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    /// <summary>
    /// The picture upright, no longer than <see cref="MaxSide"/>, as WebP; null when it cannot be read or has too many pixels. Should the image
    /// library fail to load on a machine, the upload is kept as it came (the browser already shrank it).
    /// </summary>
    internal static (byte[] Data, string ContentType, int Width, int Height)? Shrink(byte[] data, string type)
    {
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(data));
            if (codec is null) return null;
            if ((long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null) return null;
            using var upright = Upright(decoded, codec.EncodedOrigin);

            var scale = Math.Min(1.0, (double)MaxSide / Math.Max(upright.Width, upright.Height));
            var w = Math.Max(1, (int)Math.Round(upright.Width * scale));
            var h = Math.Max(1, (int)Math.Round(upright.Height * scale));
            using var fitted = w == upright.Width && h == upright.Height
                ? upright.Copy()
                : upright.Resize(new SKImageInfo(w, h, upright.ColorType, upright.AlphaType), new SKSamplingOptions(SKCubicResampler.Mitchell));
            if (fitted is null) return null;

            using var image = SKImage.FromBitmap(fitted);
            using var encoded = image.Encode(SKEncodedImageFormat.Webp, Quality);
            return encoded is null ? null : (encoded.ToArray(), "image/webp", w, h);
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
        {
            return (data, type, 0, 0);
        }
    }

    /// <summary>Phone cameras store pictures sideways with a note saying which way is up; this turns the pixels so the note is not needed.</summary>
    private static SKBitmap Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return source.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);
        float w = source.Width, h = source.Height;
        var (a, b, c, d, e, f) = origin switch
        {
            SKEncodedOrigin.TopRight => (-1f, 0f, w, 0f, 1f, 0f),
            SKEncodedOrigin.BottomRight => (-1f, 0f, w, 0f, -1f, h),
            SKEncodedOrigin.BottomLeft => (1f, 0f, 0f, 0f, -1f, h),
            SKEncodedOrigin.LeftTop => (0f, 1f, 0f, 1f, 0f, 0f),
            SKEncodedOrigin.RightTop => (0f, -1f, h, 1f, 0f, 0f),
            SKEncodedOrigin.RightBottom => (0f, -1f, h, -1f, 0f, w),
            SKEncodedOrigin.LeftBottom => (0f, 1f, 0f, -1f, 0f, w),
            _ => (1f, 0f, 0f, 0f, 1f, 0f),
        };
        canvas.SetMatrix(new SKMatrix(a, b, c, d, e, f, 0, 0, 1));
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        return result;
    }
}
