using Core.Entities.Sales;

namespace Application.IServices.Sales;

public interface ICashDrawerService
{
    // Session Management
    /// <param name="openingCash">The float in the shop's main currency.</param>
    /// <param name="others">The float in the drawer's other currencies, each in its own notes.</param>
    Task<CashDrawerSession> OpenDrawerAsync(int userId, decimal openingCash, string? notes = null, IReadOnlyCollection<DrawerCash>? others = null);

    /// <param name="actualCash">What was counted in the shop's main currency.</param>
    /// <param name="others">What was counted in the drawer's other currencies. One that is left out counts as none.</param>
    Task<CashDrawerSession> CloseDrawerAsync(int sessionId, decimal actualCash, string? notes = null, IReadOnlyCollection<DrawerCash>? others = null);
    Task<CashDrawerSession?> GetOpenSessionByUserIdAsync(int userId);

    /// <summary>
    /// Cheap lookup of the user's open session id (no Orders/CashDrops loaded) for the checkout hot path.
    /// </summary>
    Task<int?> GetOpenSessionIdByUserIdAsync(int userId);
    Task<CashDrawerSession?> GetSessionWithDetailsAsync(int sessionId);
    Task<List<CashDrawerSession>> GetSessionHistoryAsync(int userId, DateTime? startDate = null, DateTime? endDate = null);
    Task<List<CashDrawerSession>> GetAllOpenSessionsAsync();
    Task<bool> HasOpenSessionAsync(int userId);
    
    // Cash Drop Management
    /// <param name="currencyId">The currency of <paramref name="amount"/>; null is the shop's main one.</param>
    Task<CashDrop> AddCashDropAsync(int sessionId, int userId, decimal amount, string? reason = null, string? notes = null, int? currencyId = null);
    Task<List<CashDrop>> GetSessionCashDropsAsync(int sessionId);
    Task<decimal> GetTotalCashDropsAsync(int sessionId);
    
    // Session Calculations
    /// <summary>What the drawer should hold, all currencies together, in the shop's main currency.</summary>
    Task<decimal> CalculateExpectedCashAsync(int sessionId);

    /// <summary>The session currency by currency, the main one first: running figures while it is open, the stored ones once it is closed.</summary>
    Task<IReadOnlyList<DrawerCurrencyCash>> GetCashAsync(int sessionId);

    /// <summary>The currencies the drawer is opened and counted in.</summary>
    Task<IReadOnlyList<Currency>> GetDrawerCurrenciesAsync();
    Task<SessionSummary> GetSessionSummaryAsync(int sessionId);
    
    // Z-Report
    Task<ZReport> GenerateZReportAsync(int sessionId);
}

/// <summary>An amount of notes in one currency.</summary>
public sealed record DrawerCash(int CurrencyId, decimal Amount);

/// <summary>One currency of a drawer session, in its own notes.</summary>
public sealed record DrawerCurrencyCash
{
    public required int CurrencyId { get; init; }
    public required string Code { get; init; }
    public required string Notation { get; init; }
    public required bool IsMain { get; init; }
    public decimal Opening { get; init; }
    public decimal Sales { get; init; }
    public decimal Drops { get; init; }
    public decimal Expected { get; init; }
    public decimal? Actual { get; init; }
    public decimal? Difference => Actual - Expected;
}

public class SessionSummary
{
    public int SessionId { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal OpeningCash { get; set; }
    public decimal TotalCashSales { get; set; }
    public decimal TotalCardSales { get; set; }
    public decimal TotalOtherSales { get; set; }
    public decimal TotalCashDrops { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal? ActualCash { get; set; }
    public decimal? CashDifference { get; set; }
    public int TotalTransactions { get; set; }
    public decimal TotalSales { get; set; }
    public decimal TotalDiscounts { get; set; }
    public decimal TotalAdjustments { get; set; }
    public IReadOnlyList<DrawerCurrencyCash> Cash { get; set; } = [];
}

public class ZReport
{
    public int SessionId { get; set; }
    public string CashierName { get; set; } = string.Empty;
    /// <summary>The extra PC the drawer is at; null = the main PC.</summary>
    public string? PcName { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime ClosedAt { get; set; }
    
    // Opening/Closing
    public decimal OpeningCash { get; set; }
    public decimal ClosingCash { get; set; }
    
    // Sales Summary
    public int TotalTransactions { get; set; }
    public decimal TotalSales { get; set; }
    public decimal TotalDiscounts { get; set; }
    public decimal TotalAdjustments { get; set; }
    public decimal NetSales { get; set; }
    
    // Payment Methods
    public decimal CashSales { get; set; }
    public decimal CardSales { get; set; }
    public decimal OtherPayments { get; set; }
    
    // Cash Management
    public decimal TotalCashDrops { get; set; }
    public int CashDropCount { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal ActualCash { get; set; }
    public decimal CashDifference { get; set; }
    
    /// <summary>The count, currency by currency. The single figures above are the same shift in the main currency.</summary>
    public IReadOnlyList<DrawerCurrencyCash> Cash { get; set; } = [];

    /// <summary>The main currency, which every figure outside <see cref="Cash"/>, the orders and the drops is in.</summary>
    public string MainCode { get; set; } = string.Empty;
    public string MainNotation { get; set; } = string.Empty;

    // Orders
    public List<ZReportOrder> Orders { get; set; } = new();
    public List<ZReportCashDrop> CashDrops { get; set; } = new();
}

public class ZReportOrder
{
    public int OrderId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    /// <summary>In the currency the sale was made in.</summary>
    public decimal TotalAmount { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string CurrencyNotation { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
}

public class ZReportCashDrop
{
    public int Id { get; set; }
    public DateTime DroppedAt { get; set; }
    /// <summary>In the notes that were taken out.</summary>
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string CurrencyNotation { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? Notes { get; set; }
}

