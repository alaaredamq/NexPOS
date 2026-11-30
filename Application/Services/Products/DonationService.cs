using Application.IServices.Products;
using Core.Auditing;
using Core.Entities.Logging;
using Core.Entities.Products;
using Core.ICache;
using Core.IRepositories.Products;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Products;

public sealed record DonationLineInput(int ProductId, decimal Quantity);

/// <param name="Day">The local day the goods were given (not in the future).</param>
public sealed record NewDonation(DateOnly Day, string? Recipient, string? Notes, IReadOnlyList<DonationLineInput> Lines);

/// <summary>Why a donation was refused (<see cref="Code"/> is the API's error code).</summary>
public sealed class DonationRuleException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

public interface IDonationService
{
    /// <summary>Gives the goods away: takes them out of stock in one transaction. Throws <see cref="DonationRuleException"/>.</summary>
    Task<Donation> CreateAsync(NewDonation request, int userId);

    /// <summary>Takes a donation back: its units return to stock. Null for an unknown donation.</summary>
    Task<Donation?> CancelAsync(int id, int userId, string? reason);

    Task<Donation?> GetAsync(int id);

    /// <summary>Newest first; dates are UTC bounds.</summary>
    Task<IReadOnlyList<Donation>> ListAsync(DateTime? fromUtc, DateTime? toUtc);
}

/// <summary>
/// Goods the shop gives away. Stock goes out with no sale and no money, so nothing reaches the sales, the VAT return or the drawer; each line
/// keeps what the goods cost (main currency) so the shop knows the value it gave. Every stock move goes through the product history, so the
/// expiry batches follow (the earliest date leaves first).
/// </summary>
public sealed class DonationService(
    ErpDbContext db, IProductRepository products, IProductHistoryService history, ICacheService cache, IAuditTrail audit) : IDonationService
{
    public async Task<Donation> CreateAsync(NewDonation request, int userId)
    {
        var lines = request.Lines.Where(l => l.Quantity != 0).ToList();
        if (lines.Count == 0) throw new DonationRuleException("no_lines", "Add at least one product.");
        if (lines.Any(l => l.Quantity < 0)) throw new DonationRuleException("bad_quantity", "Quantities must be above zero.");
        if (lines.GroupBy(l => l.ProductId).Any(g => g.Count() > 1)) throw new DonationRuleException("duplicate_product", "Each product goes on one line.");
        if (request.Day.ToDateTime(TimeOnly.MinValue) > DateTime.Now.Date) throw new DonationRuleException("future_date", "The date cannot be in the future.");

        var ids = lines.Select(l => l.ProductId).ToList();
        var found = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (found.Count != ids.Count) throw new DonationRuleException("product_not_found", "A product on the donation no longer exists.");

        var currencies = await db.Currencies.AsNoTracking().ToListAsync();
        var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).First();
        decimal? CostInMain(Product p)
            => p.CostPrice is { } cost && currencies.FirstOrDefault(c => c.Id == p.CurrencyId) is { } from
                ? Math.Round(PriceRules.ConvertViaUsd(cost, from, main), 4)
                : null;

        var donation = new Donation
        {
            DonationDate = request.Day.ToDateTime(TimeOnly.MinValue) == DateTime.Now.Date
                ? DateTime.UtcNow
                : request.Day.ToDateTime(new TimeOnly(12, 0)).LocalToUtc(),
            Recipient = Clean(request.Recipient, 150),
            Notes = Clean(request.Notes, 500),
            UserId = userId,
            CreatedAt = DateTime.UtcNow,
            Items = lines.Select(l =>
            {
                var p = found[l.ProductId];
                return new DonationItem
                {
                    ProductId = p.Id, ProductName = p.Name, Barcode = p.Barcode, Unit = p.Unit, Quantity = l.Quantity, UnitCost = CostInMain(p),
                    CreatedAt = DateTime.UtcNow,
                };
            }).ToList(),
        };
        donation.TotalCost = Math.Round(donation.Items.Sum(i => (i.UnitCost ?? 0) * i.Quantity), 2);

        var stockBefore = found.ToDictionary(p => p.Key, p => p.Value.StockQuantity);
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            foreach (var line in lines)
            {
                if (!await products.TryDeductStockAsync(line.ProductId, line.Quantity))
                    throw new DonationRuleException("insufficient_stock",
                        $"Only {stockBefore[line.ProductId]:0.###} of '{found[line.ProductId].Name}' in stock.");
            }
            db.Donations.Add(donation);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        foreach (var item in donation.Items)
            await history.RecordMovementAsync(item.ProductId, ProductHistoryType.Donated, -item.Quantity, reason: Label(donation));
        await cache.ClearPOSCachesAsync();

        audit.LogBusiness(AuditActions.Create, $"Donation {donation.Number}: {donation.Items.Count} product(s) given away{(donation.Recipient is null ? "" : $" to {donation.Recipient}")}",
            "Donation", entityId: donation.Id, entityLabel: donation.Number,
            details: new { donation.Recipient, donation.TotalCost, lines = donation.Items.Select(i => new { i.ProductId, i.ProductName, i.Quantity }) });
        return (await GetAsync(donation.Id))!;
    }

    public async Task<Donation?> CancelAsync(int id, int userId, string? reason)
    {
        var donation = await db.Donations.Include(d => d.Items).FirstOrDefaultAsync(d => d.Id == id);
        if (donation is null) return null;
        if (donation.Status == DonationStatus.Cancelled) throw new DonationRuleException("already_cancelled", "This donation is already cancelled.");

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            foreach (var item in donation.Items)
                await products.RestoreStockAsync(item.ProductId, item.Quantity);
            donation.Status = DonationStatus.Cancelled;
            donation.CancelledAt = DateTime.UtcNow;
            donation.CancelReason = Clean(reason, 500);
            donation.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        foreach (var item in donation.Items)
            await history.RecordMovementAsync(item.ProductId, ProductHistoryType.DonationReturned, item.Quantity, reason: $"{donation.Number} cancelled");
        await cache.ClearPOSCachesAsync();

        audit.LogBusiness(AuditActions.Update, $"Donation {donation.Number} cancelled: its units went back into stock", "Donation",
            entityId: donation.Id, entityLabel: donation.Number, details: new { reason = donation.CancelReason, cancelledBy = userId });
        return donation;
    }

    public Task<Donation?> GetAsync(int id) => db.Donations.AsNoTracking().Include(d => d.Items).FirstOrDefaultAsync(d => d.Id == id);

    public async Task<IReadOnlyList<Donation>> ListAsync(DateTime? fromUtc, DateTime? toUtc)
    {
        var query = db.Donations.AsNoTracking().Include(d => d.Items).AsQueryable();
        if (fromUtc is { } from) query = query.Where(d => d.DonationDate >= from);
        if (toUtc is { } to) query = query.Where(d => d.DonationDate <= to);
        return await query.OrderByDescending(d => d.DonationDate).ThenByDescending(d => d.Id).ToListAsync();
    }

    private static string Label(Donation d) => d.Recipient is null ? d.Number : $"{d.Number} - {d.Recipient}";

    private static string? Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
