using Application.IServices.Base;
using Application.IServices.Products;
using Application.Services.Sales;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Logging;
using Core.Entities.Products;
using Core.Entities.Sales;
using Core.ICache;
using Core.IRepositories.Products;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Products;

public sealed record DonationLineInput(int ProductId, decimal Quantity);

/// <param name="Day">The local day the goods were given (not in the future).</param>
public sealed record NewDonation(DateOnly Day, string? Recipient, string? Notes, IReadOnlyList<DonationLineInput> Lines);

/// <param name="Day">The local day the money was given (not in the future).</param>
/// <param name="Amount">Above zero, in <paramref name="CurrencyId"/>.</param>
/// <param name="PaidFrom">The drawer (a cash drop on the user's open drawer), the Whish wallet (a withdrawal), or recorded only.</param>
public sealed record NewMoneyDonation(DateOnly Day, string? Recipient, string? Notes, decimal Amount, int CurrencyId, ExpensePaidFrom PaidFrom);

/// <summary>What the money form offers: the active currencies (the main one first) and whether a Whish wallet is set up.</summary>
public sealed record DonationOptions(IReadOnlyList<Currency> Currencies, int DefaultCurrencyId, bool HasWhishWallet);

/// <summary>Why a donation was refused (<see cref="Code"/> is the API's error code).</summary>
public sealed class DonationRuleException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

public interface IDonationService
{
    /// <summary>Gives the goods away: takes them out of stock in one transaction. Throws <see cref="DonationRuleException"/>.</summary>
    Task<Donation> CreateAsync(NewDonation request, int userId);

    /// <summary>Gives an amount of money away: no stock moves. Paid from the drawer or Whish, the money leaves them in the same transaction.</summary>
    Task<Donation> CreateMoneyAsync(NewMoneyDonation request, int userId);

    /// <summary>Takes a donation back: its units return to stock (a money donation's cash drop or wallet row stays: the money did leave).
    /// Null for an unknown donation.</summary>
    Task<Donation?> CancelAsync(int id, int userId, string? reason);

    Task<Donation?> GetAsync(int id);

    Task<DonationOptions> OptionsAsync();

    /// <summary>Newest first; dates are UTC bounds.</summary>
    Task<IReadOnlyList<Donation>> ListAsync(DateTime? fromUtc, DateTime? toUtc);
}

/// <summary>
/// What the shop gives away: goods or an amount of money. For money, the drawer or the Whish wallet pays like an expense does (a cash drop or a
/// withdrawal); a money donation is not an expense, so it is not in the expenses or their VAT. Goods: Stock goes out with no sale and no money, so nothing reaches the sales, the VAT return or the drawer; each line
/// keeps what the goods cost (main currency) so the shop knows the value it gave. Every stock move goes through the product history, so the
/// expiry batches follow (the earliest date leaves first).
/// </summary>
public sealed class DonationService(
    ErpDbContext db, IProductRepository products, IProductHistoryService history, ICacheService cache, IAuditTrail audit,
    ICurrencyConversionService conversion) : IDonationService
{
    public async Task<Donation> CreateMoneyAsync(NewMoneyDonation request, int userId)
    {
        var amount = Math.Round(request.Amount, 2);
        if (amount <= 0) throw new DonationRuleException("bad_amount", "The amount must be above zero.");
        if (request.Day.ToDateTime(TimeOnly.MinValue) > DateTime.Now.Date) throw new DonationRuleException("future_date", "The date cannot be in the future.");
        if (!await db.Currencies.AnyAsync(c => c.Id == request.CurrencyId))
            throw new DonationRuleException("unknown_currency", "Pick the currency it was given in.");

        // Where the money comes from is checked up front, so nothing is half-saved.
        CashDrawerSession? drawer = null;
        Wallet? wallet = null;
        if (request.PaidFrom == ExpensePaidFrom.Drawer)
        {
            drawer = await db.Set<CashDrawerSession>().AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId && s.IsOpen && !s.IsDeleted)
                ?? throw new DonationRuleException("drawer_not_open", "Open your cash drawer first to give from it.");
        }
        else if (request.PaidFrom == ExpensePaidFrom.Whish)
        {
            wallet = await db.Wallets.AsNoTracking().Where(w => w.Provider == WalletProvider.Whish && w.IsActive && !w.IsDeleted).OrderBy(w => w.Id).FirstOrDefaultAsync()
                ?? throw new DonationRuleException("no_whish_wallet", "Set up the shop's Whish wallet first.");
        }

        var mainCurrencyId = await conversion.GetSystemDefaultCurrencyIdAsync();
        var inMain = Math.Round(await conversion.ConvertAmountAsync(amount, request.CurrencyId, mainCurrencyId), 2);
        var donation = new Donation
        {
            Kind = DonationKind.Money,
            DonationDate = DateOf(request.Day),
            Recipient = Clean(request.Recipient, 150),
            Notes = Clean(request.Notes, 500),
            Amount = amount,
            CurrencyId = request.CurrencyId,
            PaidFrom = request.PaidFrom,
            TotalCost = inMain,
            UserId = userId,
            CreatedAt = DateTime.UtcNow,
        };

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Donations.Add(donation);
            await db.SaveChangesAsync();

            if (drawer is not null)
            {
                // The drop is worth so much in the shop's main currency, and takes the notes the money was given in.
                var drop = await new CashDrop(drawer.Id, userId, inMain, $"Donation {donation.Number}", Label(donation)).TakenInAsync(db, request.CurrencyId, amount);
                db.Set<CashDrop>().Add(drop);
                await db.SaveChangesAsync();
                donation.CashDropId = drop.Id;
            }
            else if (wallet is not null)
            {
                var row = new WalletTransaction(wallet.Id, WalletTransactionType.Withdrawal, -amount, request.CurrencyId, userId, donation.Number, Label(donation));
                db.WalletTransactions.Add(row);
                await db.SaveChangesAsync();
                donation.WalletTransactionId = row.Id;
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        audit.LogBusiness(AuditActions.Create,
            $"Donation {donation.Number}: {amount:0.##} given{(donation.Recipient is null ? "" : $" to {donation.Recipient}")}, paid from {request.PaidFrom}",
            "Donation", entityId: donation.Id, entityLabel: donation.Number,
            details: new { donation.Recipient, amount, donation.CurrencyId, donation.TotalCost, paidFrom = request.PaidFrom.ToString(), donation.CashDropId, donation.WalletTransactionId });
        return (await GetAsync(donation.Id))!;
    }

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
            DonationDate = DateOf(request.Day),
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
        if (donation.Items.Count > 0) await cache.ClearPOSCachesAsync();

        audit.LogBusiness(AuditActions.Update,
            donation.Kind == DonationKind.Money ? $"Donation {donation.Number} cancelled" : $"Donation {donation.Number} cancelled: its units went back into stock", "Donation",
            entityId: donation.Id, entityLabel: donation.Number, details: new { reason = donation.CancelReason, cancelledBy = userId });
        return donation;
    }

    public Task<Donation?> GetAsync(int id)
        => db.Donations.AsNoTracking().Include(d => d.Items).Include(d => d.Currency).FirstOrDefaultAsync(d => d.Id == id);

    public async Task<IReadOnlyList<Donation>> ListAsync(DateTime? fromUtc, DateTime? toUtc)
    {
        var query = db.Donations.AsNoTracking().Include(d => d.Items).Include(d => d.Currency).AsQueryable();
        if (fromUtc is { } from) query = query.Where(d => d.DonationDate >= from);
        if (toUtc is { } to) query = query.Where(d => d.DonationDate <= to);
        return await query.OrderByDescending(d => d.DonationDate).ThenByDescending(d => d.Id).ToListAsync();
    }

    public async Task<DonationOptions> OptionsAsync()
    {
        var currencies = await db.Currencies.AsNoTracking().Where(c => c.IsActive).ToListAsync();
        currencies = currencies.OrderByDescending(c => c.IsDefault).ThenBy(c => c.Code).ToList();
        var hasWhish = await db.Wallets.AnyAsync(w => w.Provider == WalletProvider.Whish && w.IsActive && !w.IsDeleted);
        return new DonationOptions(currencies, currencies.FirstOrDefault(c => c.IsDefault)?.Id ?? currencies.FirstOrDefault()?.Id ?? 1, hasWhish);
    }

    /// <summary>The picked day at midday, so it stays on that day in any time zone; today keeps the real time.</summary>
    private static DateTime DateOf(DateOnly day)
        => day.ToDateTime(TimeOnly.MinValue) == DateTime.Now.Date ? DateTime.UtcNow : day.ToDateTime(new TimeOnly(12, 0)).LocalToUtc();

    private static string Label(Donation d) => d.Recipient is null ? d.Number : $"{d.Number} - {d.Recipient}";

    private static string? Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
