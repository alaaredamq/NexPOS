using Core.Entities.Sales;
using Core.IRepositories.Base;

namespace Core.IRepositories.Sales;

public interface ICashDrawerSessionRepository : IBaseRepository<CashDrawerSession, int>
{
    Task<CashDrawerSession?> GetOpenSessionByUserIdAsync(int userId);

    /// <summary>The payment method name of each order's receipt, by order id. An order with no receipt is left out.</summary>
    Task<Dictionary<int, string>> GetPaymentMethodNamesByOrderIdsAsync(IReadOnlyCollection<int> orderIds);

    /// <summary>
    /// The payment lines of each order's receipt that was settled more than one way (part paid now, the rest on the customer's
    /// account), by order id. A sale paid one way is left out: its receipt's method speaks for the whole total.
    /// </summary>
    Task<Dictionary<int, IReadOnlyList<OrderPaymentPart>>> GetSplitPaymentsByOrderIdsAsync(IReadOnlyCollection<int> orderIds);

    /// <summary>What each cash sale left in the drawer, per currency, by order id. An order whose receipt has no cash rows (not a cash
    /// sale, or one from before they were kept) is left out.</summary>
    Task<Dictionary<int, IReadOnlyList<OrderCashPart>>> GetCashByOrderIdsAsync(IReadOnlyCollection<int> orderIds);

    /// <summary>
    /// Returns just the id of the user's open session (or null). Unlike
    /// <see cref="GetOpenSessionByUserIdAsync"/> this does not load the session's Orders/CashDrops,
    /// so it stays cheap even late in a busy shift - used on the checkout hot path.
    /// </summary>
    Task<int?> GetOpenSessionIdByUserIdAsync(int userId);

    Task<List<CashDrawerSession>> GetSessionsByUserIdAsync(int userId, DateTime? startDate = null, DateTime? endDate = null);
    Task<CashDrawerSession?> GetSessionWithDetailsAsync(int sessionId);
    Task<List<CashDrawerSession>> GetAllOpenSessionsAsync();
    Task<bool> HasOpenSessionAsync(int userId);
}

/// <summary>One payment line of a sale: the method's name and the amount settled by it.</summary>
public sealed record OrderPaymentPart(string Method, decimal Amount);

/// <summary>Cash a sale left in the drawer in one currency: handed over less change given.</summary>
public sealed record OrderCashPart(int CurrencyId, decimal Net);

