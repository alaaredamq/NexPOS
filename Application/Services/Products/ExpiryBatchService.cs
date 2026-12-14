using Core.Entities.Products;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Products;

/// <summary>One expiry batch as the pages show it.</summary>
/// <param name="DaysLeft">Days from today to the expiry date (negative once expired).</param>
public sealed record ExpiryBatchRow(
    int Id, int ProductId, string ProductName, string? Barcode, string? Unit, DateOnly ExpiryDate, decimal Quantity, decimal InitialQuantity,
    int? PurchaseId, string? Note, int DaysLeft);

/// <summary>A product's stock split by expiry date: its batches (earliest first) and the units with no date.</summary>
public sealed record ProductExpiry(int ProductId, decimal Stock, decimal Undated, IReadOnlyList<ExpiryBatchRow> Batches);

/// <summary>Why a batch change was refused (<see cref="Code"/> is the API's error code).</summary>
public sealed class ExpiryBatchException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public interface IExpiryBatchService
{
    /// <summary>Units that just came into stock with an expiry date (a purchase line, units added by hand).</summary>
    Task AddAsync(int productId, DateOnly expiry, decimal quantity, int? purchaseId = null, string? note = null);

    /// <summary>Gives a date to units already in stock that have none. Refused when there are not that many undated units.</summary>
    Task AssignAsync(int productId, DateOnly expiry, decimal quantity, string? note = null);

    /// <summary>Corrects a batch to <paramref name="quantity"/> units (0 empties it); the difference goes back to undated stock. Stock itself
    /// does not change.</summary>
    Task<bool> SetQuantityAsync(int batchId, decimal quantity);

    /// <summary>
    /// Keeps the batches in step with a stock movement (called by the product history for every one). Units leaving take from the batch that
    /// expires first (a cancelled purchase first from its own batches), and a sale remembers which batches it took from; units back from a
    /// cancelled sale return to those batches. The batches never end above the stock.
    /// </summary>
    Task OnMovementAsync(int productId, ProductHistoryType type, decimal change, int? orderId, int? purchaseId);

    Task<ProductExpiry?> ForProductAsync(int productId);

    /// <summary>Batches with units left, earliest expiry first; <paramref name="withinDays"/> keeps those expiring by today + that many days
    /// (expired ones included).</summary>
    Task<IReadOnlyList<ExpiryBatchRow>> ListAsync(int? withinDays, string? search);
}

public sealed class ExpiryBatchService(ErpDbContext db) : IExpiryBatchService
{
    public async Task AddAsync(int productId, DateOnly expiry, decimal quantity, int? purchaseId = null, string? note = null)
    {
        if (quantity <= 0) return;
        // Packs received with a date are that many singles with the date: the stock is the single product's.
        (productId, var each) = await PackStock.SourceAsync(db, productId);
        quantity *= each;
        var date = expiry.ToDateTime(TimeOnly.MinValue);

        // Units added by hand with a date that already has a batch join it; a purchase keeps its own batch (cancelling it takes those back).
        var same = purchaseId is null
            ? await db.ProductBatches.FirstOrDefaultAsync(b => b.ProductId == productId && b.ExpiryDate == date && b.PurchaseId == null)
            : null;
        if (same is not null)
        {
            same.Quantity += quantity;
            same.InitialQuantity += quantity;
            same.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            db.ProductBatches.Add(new ProductBatch
            {
                ProductId = productId,
                ExpiryDate = date,
                Quantity = quantity,
                InitialQuantity = quantity,
                PurchaseId = purchaseId,
                Note = Clean(note),
                CreatedAt = DateTime.UtcNow,
            });
        }

        await db.SaveChangesAsync();
        await ReconcileAsync(productId);
    }

    public async Task AssignAsync(int productId, DateOnly expiry, decimal quantity, string? note = null)
    {
        if (quantity <= 0) throw new ExpiryBatchException("invalid_quantity", "Enter how many units expire on that day.");
        (productId, var each) = await PackStock.SourceAsync(db, productId);
        quantity *= each;
        var stock = await StockAsync(productId) ?? throw new ExpiryBatchException("product_not_found", "The product does not exist.");
        var dated = await db.ProductBatches.Where(b => b.ProductId == productId).SumAsync(b => (decimal?)b.Quantity) ?? 0;
        var undated = Math.Max(0, stock - dated);
        if (quantity > undated)
            throw new ExpiryBatchException("not_enough_undated", $"Only {undated:0.###} unit(s) in stock have no expiry date yet.");
        await AddAsync(productId, expiry, quantity, null, note);
    }

    public async Task<bool> SetQuantityAsync(int batchId, decimal quantity)
    {
        if (quantity < 0) throw new ExpiryBatchException("invalid_quantity", "A batch cannot hold fewer than 0 units.");
        var batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == batchId);
        if (batch is null) return false;

        if (quantity > batch.Quantity)
        {
            var stock = await StockAsync(batch.ProductId) ?? 0;
            var others = await db.ProductBatches.Where(b => b.ProductId == batch.ProductId && b.Id != batchId).SumAsync(b => (decimal?)b.Quantity) ?? 0;
            if (quantity > stock - others)
                throw new ExpiryBatchException("not_enough_undated", $"The product has {Math.Max(0, stock - others):0.###} unit(s) this batch could hold.");
        }

        batch.Quantity = quantity;
        batch.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task OnMovementAsync(int productId, ProductHistoryType type, decimal change, int? orderId, int? purchaseId)
    {
        if (change < 0)
        {
            var left = -change;
            var batches = await db.ProductBatches.Where(b => b.ProductId == productId && b.Quantity > 0)
                .OrderBy(b => b.ExpiryDate).ThenBy(b => b.Id).ToListAsync();

            // A cancelled purchase takes back the very units it brought, then (if those were sold already) the earliest others.
            if (purchaseId is not null)
                batches = batches.OrderBy(b => b.PurchaseId == purchaseId ? 0 : 1).ThenBy(b => b.ExpiryDate).ThenBy(b => b.Id).ToList();

            foreach (var batch in batches)
            {
                if (left <= 0) break;
                var take = Math.Min(batch.Quantity, left);
                batch.Quantity -= take;
                batch.UpdatedAt = DateTime.UtcNow;
                left -= take;
                if (type == ProductHistoryType.Sold && orderId is not null)
                    db.ProductBatchAllocations.Add(new ProductBatchAllocation
                    {
                        BatchId = batch.Id, OrderId = orderId.Value, ProductId = productId, Quantity = take, CreatedAt = DateTime.UtcNow,
                    });
            }
            await db.SaveChangesAsync();
        }
        else if (change > 0 && type == ProductHistoryType.SaleReturned && orderId is not null)
        {
            var left = change;
            var taken = await db.ProductBatchAllocations.Include(a => a.Batch)
                .Where(a => a.OrderId == orderId && a.ProductId == productId).OrderBy(a => a.Id).ToListAsync();
            foreach (var allocation in taken)
            {
                if (left <= 0) break;
                var back = Math.Min(allocation.Quantity, left);
                allocation.Batch.Quantity += back;
                allocation.Batch.UpdatedAt = DateTime.UtcNow;
                left -= back;
                if (back == allocation.Quantity) db.ProductBatchAllocations.Remove(allocation);
                else allocation.Quantity -= back;
            }
            await db.SaveChangesAsync();
        }

        await ReconcileAsync(productId);
    }

    public async Task<ProductExpiry?> ForProductAsync(int productId)
    {
        var stock = await StockAsync(productId);
        if (stock is null) return null;
        var rows = await Rows(db.ProductBatches.Where(b => b.ProductId == productId && b.Quantity > 0));
        return new ProductExpiry(productId, stock.Value, Math.Max(0, stock.Value - rows.Sum(r => r.Quantity)), rows);
    }

    public async Task<IReadOnlyList<ExpiryBatchRow>> ListAsync(int? withinDays, string? search)
    {
        var query = db.ProductBatches.Where(b => b.Quantity > 0 && !b.Product.IsDeleted);
        if (withinDays is { } days)
        {
            var until = Today().AddDays(days).ToDateTime(TimeOnly.MinValue);
            query = query.Where(b => b.ExpiryDate <= until);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            query = query.Where(b => EF.Functions.Like(b.Product.Name, $"%{q}%") || b.Product.Barcode == q);
        }
        return await Rows(query);
    }

    /// <summary>The batches never hold more than the stock: anything over (stock moved by a path that did not say how) leaves the batch that
    /// expires first.</summary>
    private async Task ReconcileAsync(int productId)
    {
        var stock = Math.Max(0, await StockAsync(productId) ?? 0);
        var batches = await db.ProductBatches.Where(b => b.ProductId == productId && b.Quantity > 0)
            .OrderBy(b => b.ExpiryDate).ThenBy(b => b.Id).ToListAsync();
        var over = batches.Sum(b => b.Quantity) - stock;
        if (over <= 0) return;
        foreach (var batch in batches)
        {
            if (over <= 0) break;
            var take = Math.Min(batch.Quantity, over);
            batch.Quantity -= take;
            batch.UpdatedAt = DateTime.UtcNow;
            over -= take;
        }
        await db.SaveChangesAsync();
    }

    private async Task<List<ExpiryBatchRow>> Rows(IQueryable<ProductBatch> query)
    {
        var today = Today();
        var rows = await query.AsNoTracking()
            .OrderBy(b => b.ExpiryDate).ThenBy(b => b.Product.Name).ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.ProductId, b.Product.Name, b.Product.Barcode, b.Product.Unit, b.ExpiryDate, b.Quantity, b.InitialQuantity, b.PurchaseId, b.Note })
            .ToListAsync();
        return rows.Select(b =>
        {
            var date = DateOnly.FromDateTime(b.ExpiryDate);
            return new ExpiryBatchRow(b.Id, b.ProductId, b.Name, string.IsNullOrWhiteSpace(b.Barcode) ? null : b.Barcode, b.Unit, date, b.Quantity,
                b.InitialQuantity, b.PurchaseId, b.Note, date.DayNumber - today.DayNumber);
        }).ToList();
    }

    private Task<decimal?> StockAsync(int productId)
        => db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => (decimal?)p.StockQuantity).FirstOrDefaultAsync();

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow.UtcToLocal());

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim()[..Math.Min(text.Trim().Length, 200)];
}
