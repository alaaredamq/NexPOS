using Core.Entities.Sales;
using Core.IRepositories.Sales;
using Infrastructure.Data;
using Infrastructure.Repositories.Base;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories.Sales;

public class CashDrawerSessionRepository : BaseRepository<CashDrawerSession, int>, ICashDrawerSessionRepository
{
    private readonly ErpDbContext _context;

    public CashDrawerSessionRepository(ErpDbContext context, IServiceProvider serviceProvider) 
        : base(context, serviceProvider)
    {
        _context = context;
    }

    public async Task<CashDrawerSession?> GetOpenSessionByUserIdAsync(int userId)
    {
        return await _Entities
            .Include(s => s.User)
            .Include(s => s.CashDrops)
            .Include(s => s.Orders)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.UserId == userId && s.IsOpen);
    }

    public async Task<Dictionary<int, string>> GetPaymentMethodNamesByOrderIdsAsync(IReadOnlyCollection<int> orderIds)
    {
        if (orderIds.Count == 0) return new Dictionary<int, string>();

        var rows = await _context.Receipts.AsNoTracking()
            .Where(r => orderIds.Contains(r.OrderId) && !r.IsDeleted)
            .Select(r => new { r.OrderId, r.Id, Method = r.PaymentMethod.Name })
            .ToListAsync();

        // One receipt per sale in practice; if there are more, the newest one speaks for the order.
        return rows.GroupBy(r => r.OrderId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Id).First().Method);
    }

    public async Task<Dictionary<int, IReadOnlyList<OrderPaymentPart>>> GetSplitPaymentsByOrderIdsAsync(IReadOnlyCollection<int> orderIds)
    {
        if (orderIds.Count == 0) return new Dictionary<int, IReadOnlyList<OrderPaymentPart>>();

        var rows = await _context.ReceiptPayments.AsNoTracking()
            .Where(p => !p.IsDeleted && !p.Receipt.IsDeleted && orderIds.Contains(p.Receipt.OrderId))
            .Select(p => new { p.Receipt.OrderId, p.ReceiptId, Method = p.PaymentMethod.Name, p.Amount })
            .ToListAsync();

        // The newest receipt speaks for the order (as above); only one settled more than one way is a split.
        return rows.GroupBy(r => r.OrderId)
            .Select(g => g.Where(r => r.ReceiptId == g.Max(x => x.ReceiptId)).ToList())
            .Where(parts => parts.Count > 1)
            .ToDictionary(parts => parts[0].OrderId,
                parts => (IReadOnlyList<OrderPaymentPart>)parts.Select(p => new OrderPaymentPart(p.Method, p.Amount)).ToList());
    }

    public async Task<Dictionary<int, IReadOnlyList<OrderCashPart>>> GetCashByOrderIdsAsync(IReadOnlyCollection<int> orderIds)
    {
        if (orderIds.Count == 0) return new Dictionary<int, IReadOnlyList<OrderCashPart>>();

        var rows = await _context.ReceiptCash.AsNoTracking()
            .Where(c => !c.Receipt.IsDeleted && orderIds.Contains(c.Receipt.OrderId))
            .Select(c => new { c.Receipt.OrderId, c.ReceiptId, c.CurrencyId, c.Received, c.ChangeGiven })
            .ToListAsync();

        return rows.GroupBy(r => r.OrderId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<OrderCashPart>)g.Where(r => r.ReceiptId == g.Max(x => x.ReceiptId))
                .Select(r => new OrderCashPart(r.CurrencyId, r.Received - r.ChangeGiven)).ToList());
    }

    public async Task<int?> GetOpenSessionIdByUserIdAsync(int userId)
    {
        return await _Entities
            .Where(s => s.UserId == userId && s.IsOpen)
            .Select(s => (int?)s.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<List<CashDrawerSession>> GetSessionsByUserIdAsync(int userId, DateTime? startDate = null, DateTime? endDate = null)
    {
        var query = _Entities
            .Include(s => s.User)
            .Include(s => s.CashDrops)
            .Include(s => s.Counts)
            .AsSplitQuery()
            .Where(s => s.UserId == userId);

        if (startDate.HasValue)
        {
            query = query.Where(s => s.OpenedAt >= startDate.Value);
        }

        if (endDate.HasValue)
        {
            query = query.Where(s => s.OpenedAt <= endDate.Value);
        }

        return await query
            .OrderByDescending(s => s.OpenedAt)
            .ToListAsync();
    }

    public async Task<CashDrawerSession?> GetSessionWithDetailsAsync(int sessionId)
    {
        return await _Entities
            .Include(s => s.User)
            .Include(s => s.CashDrops)
                .ThenInclude(cd => cd.User)
            .Include(s => s.Counts)
            .Include(s => s.Orders)
                .ThenInclude(o => o.Cart)
                    .ThenInclude(c => c.CartItems)
            .Include(s => s.Orders)
                .ThenInclude(o => o.Customer)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == sessionId);
    }

    public async Task<List<CashDrawerSession>> GetAllOpenSessionsAsync()
    {
        return await _Entities
            .Include(s => s.User)
            .Where(s => s.IsOpen)
            .OrderBy(s => s.OpenedAt)
            .ToListAsync();
    }

    public async Task<bool> HasOpenSessionAsync(int userId)
    {
        return await _Entities.AnyAsync(s => s.UserId == userId && s.IsOpen);
    }
}

