using Core.Entities.Products;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data;

/// <param name="ProductId">The product whose stock is really counted (the product itself when it is not a pack).</param>
/// <param name="UnitsEach">How many of its units one unit of the asked product is (6 for a 6-pack, 1 when it is not a pack).</param>
public readonly record struct StockSource(int ProductId, decimal UnitsEach);

/// <summary>
/// A pack (<see cref="Product.SharesSingleStock"/>) has no stock of its own. Whatever moves its stock moves the single product's instead, and its
/// <see cref="Product.StockQuantity"/> is kept at the number of whole packs the singles can fill, so every screen that reads a stock figure
/// is right without knowing about packs.
/// </summary>
public static class PackStock
{
    /// <summary>A pack of packs (a carton of 6-packs) leads to the bottle; the limit only stops a link that points back at itself.</summary>
    private const int MaxDepth = 5;

    public static async Task<StockSource> SourceAsync(ErpDbContext db, int productId)
    {
        var id = productId;
        var each = 1m;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            var current = id;
            var link = await db.Products.AsNoTracking()
                .Where(p => p.Id == current && p.IsPack && p.PackSize > 0 && p.SingleProductId != null)
                .Select(p => new { SingleId = p.SingleProductId!.Value, Size = p.PackSize!.Value })
                .FirstOrDefaultAsync();
            if (link is null) break;
            id = link.SingleId;
            each *= link.Size;
        }
        return new StockSource(id, each);
    }

    /// <summary>Recounts the packs made of <paramref name="productId"/> after its stock changed.</summary>
    public static Task SyncPacksAsync(ErpDbContext db, int productId) => SyncAsync(db, productId, 0);

    private static async Task SyncAsync(ErpDbContext db, int productId, int depth)
    {
        if (depth >= MaxDepth) return;
        var packs = await db.Products.AsNoTracking()
            .Where(p => p.SingleProductId == productId && p.IsPack && p.PackSize > 0)
            .Select(p => new { p.Id, Size = p.PackSize!.Value, p.StockQuantity })
            .ToListAsync();
        if (packs.Count == 0) return;

        var stock = await StockAsync(db, productId);
        foreach (var pack in packs)
        {
            var whole = Math.Max(0, Math.Floor(stock / pack.Size));
            if (whole != pack.StockQuantity)
            {
                await db.Products.Where(p => p.Id == pack.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.StockQuantity, whole).SetProperty(p => p.UpdatedAt, DateTime.UtcNow));
                RefreshTracked(db, pack.Id, whole);
            }
            await SyncAsync(db, pack.Id, depth + 1);
        }
    }

    /// <summary>The stock moved through ExecuteUpdate: a copy this context already loaded would still say the old figure.</summary>
    public static async Task RefreshTrackedAsync(ErpDbContext db, int productId)
    {
        if (db.Products.Local.Any(p => p.Id == productId)) RefreshTracked(db, productId, await StockAsync(db, productId));
    }

    private static void RefreshTracked(ErpDbContext db, int productId, decimal stock)
    {
        var tracked = db.Products.Local.FirstOrDefault(p => p.Id == productId);
        if (tracked is null) return;
        var property = db.Entry(tracked).Property(p => p.StockQuantity);
        property.CurrentValue = stock;
        property.OriginalValue = stock;
        property.IsModified = false;
    }

    private static Task<decimal> StockAsync(ErpDbContext db, int productId)
        => db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.StockQuantity).FirstOrDefaultAsync();
}
