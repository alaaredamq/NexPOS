using Application.IServices.Sales;
using Core.Discounts;
using Core.Entities.Sales;
using Core.Enum;
using Core.IRepositories.Sales;
using Microsoft.Extensions.Logging;

namespace Application.Services.Sales;

public class CashDrawerService : ICashDrawerService
{
    private readonly ICashDrawerSessionRepository _sessionRepository;
    private readonly ICashDropRepository _cashDropRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly ILogger<CashDrawerService> _logger;
    private readonly ICurrencyRepository _currencies;
    private readonly Application.IServices.Licensing.ICurrentPc? _pc;

    public CashDrawerService(
        ICashDrawerSessionRepository sessionRepository,
        ICashDropRepository cashDropRepository,
        IOrderRepository orderRepository,
        ILogger<CashDrawerService> logger,
        ICurrencyRepository currencies,
        Application.IServices.Licensing.ICurrentPc? pc = null)
    {
        _pc = pc;
        _currencies = currencies;
        _sessionRepository = sessionRepository;
        _cashDropRepository = cashDropRepository;
        _orderRepository = orderRepository;
        _logger = logger;
    }

    /// <summary>
    /// The session's orders that still count as sales. A cancelled/returned order (e.g. from a voided
    /// receipt) was handed back, so the drawer must not expect its money.
    /// </summary>
    private static List<Order> SoldOrders(CashDrawerSession session) =>
        session.Orders
            .Where(o => o.Status != (int)OrderStatus.Cancelled && o.Status != (int)OrderStatus.Returned)
            .ToList();

    /// <summary>
    /// Discounts given and cash-rounding adjustments across the orders, worked out from each order's cart.
    /// A percentage discount has no DiscountAmount on its cart, so it goes through <see cref="DiscountBreakdown"/>;
    /// reading DiscountAmount alone left those sales out of the discount total and counted their discount as
    /// an adjustment.
    /// </summary>
    private static (decimal Discounts, decimal Adjustments) DiscountsAndAdjustments(IEnumerable<Order> orders, DrawerMoney money)
    {
        decimal discounts = 0, adjustments = 0;
        foreach (var order in orders.Where(o => o.Cart != null))
        {
            var subtotal = order.Cart.CartItems?.Sum(ci => ci.TotalPrice) ?? 0;
            var discount = DiscountBreakdown.From(subtotal, order.Cart.DiscountAmount, order.Cart.DiscountPercentage);
            discounts += money.ToMain(discount.Amount, order.CurrencyId);
            adjustments += money.ToMain(order.TotalAmount - (subtotal - discount.Amount), order.CurrencyId);
        }

        return (discounts, adjustments);
    }

    private async Task<DrawerMoney> MoneyAsync() => new(await _currencies.GetAllAsync());

    /// <summary>
    /// Money per kind of payment, in the main currency. Only cash sales end up in the drawer; card, Whish and customer-debt sales do not.
    /// <paramref name="Notes"/> is the cash per currency as it really lies in the drawer.
    /// </summary>
    private sealed record PaymentSplit(decimal Cash, decimal Card, decimal Other, IReadOnlyDictionary<int, string> MethodByOrder,
        IReadOnlyDictionary<int, decimal> Notes);

    /// <summary>
    /// Splits the sold orders by their receipt's payment method. A sale with no receipt (or a test double that knows none) counts as cash,
    /// which is how every sale was counted before methods were told apart. A sale settled more than one way (part paid now in cash, the
    /// rest on the customer's account) counts each of its payment lines under its own kind, so only the cash part is in the drawer.
    /// A sale that does not say which notes changed hands left its own currency in the drawer.
    /// </summary>
    private async Task<PaymentSplit> SplitByPaymentAsync(IReadOnlyCollection<Order> orders, DrawerMoney money)
    {
        var orderIds = orders.Select(o => o.Id).Distinct().ToList();
        var methods = await _sessionRepository.GetPaymentMethodNamesByOrderIdsAsync(orderIds)
            ?? new Dictionary<int, string>();
        var splits = await _sessionRepository.GetSplitPaymentsByOrderIdsAsync(orderIds)
            ?? new Dictionary<int, IReadOnlyList<OrderPaymentPart>>();
        var handedOver = await _sessionRepository.GetCashByOrderIdsAsync(orderIds)
            ?? new Dictionary<int, IReadOnlyList<OrderCashPart>>();
        decimal cash = 0, card = 0, other = 0;
        var notes = new Dictionary<int, decimal>();

        void AddNotes(int currencyId, decimal amount)
        {
            var id = money.IdOrMain(currencyId);
            notes[id] = notes.GetValueOrDefault(id) + amount;
        }

        void Add(Order order, string? method, decimal amount)
        {
            var inMain = money.ToMain(amount, order.CurrencyId);
            switch (PaymentKinds.Of(method))
            {
                case PaymentKind.Card: card += inMain; break;
                case PaymentKind.Other: other += inMain; break;
                default:
                    cash += inMain;
                    if (!handedOver.ContainsKey(order.Id)) AddNotes(order.CurrencyId, amount);
                    break;
            }
        }

        var methodByOrder = new Dictionary<int, string>(methods);
        foreach (var order in orders)
        {
            if (splits.TryGetValue(order.Id, out var parts))
            {
                foreach (var part in parts) Add(order, part.Method, part.Amount);
                methodByOrder[order.Id] = string.Join(" + ", parts.Select(p => p.Method));
            }
            else
            {
                Add(order, methods.GetValueOrDefault(order.Id), order.TotalAmount);
            }

            foreach (var part in handedOver.GetValueOrDefault(order.Id) ?? []) AddNotes(part.CurrencyId, part.Net);
        }

        return new PaymentSplit(cash, card, other, methodByOrder, notes);
    }

    /// <summary>The session currency by currency. An open one is worked out now; a closed one is what was stored when it closed.</summary>
    private static List<DrawerCurrencyCash> CashOf(CashDrawerSession session, PaymentSplit? split, DrawerMoney money)
    {
        DrawerCurrencyCash Row(int currencyId, decimal opening, decimal sales, decimal drops, decimal expected, decimal? actual)
        {
            var currency = money.Find(currencyId);
            return new DrawerCurrencyCash
            {
                CurrencyId = currencyId,
                Code = currency?.Code ?? string.Empty,
                Notation = currency?.Notation ?? "$",
                IsMain = currencyId == money.MainId,
                Opening = opening, Sales = sales, Drops = drops, Expected = expected, Actual = actual,
            };
        }

        List<DrawerCurrencyCash> rows;
        if (split is null)
        {
            rows = session.Counts.Count > 0
                ? session.Counts.Select(c => Row(c.CurrencyId, c.Opening, c.Sales ?? 0, c.Drops ?? 0, c.Expected ?? c.Opening, c.Actual)).ToList()
                // Closed before the drawer was counted per currency: one figure, in the main currency.
                : [Row(money.MainId, session.OpeningCash, session.TotalCash ?? 0, session.TotalCashDrops ?? 0, session.ExpectedCash ?? session.OpeningCash, session.ActualCash)];
        }
        else
        {
            var opening = session.Counts.Count > 0
                ? session.Counts.ToDictionary(c => c.CurrencyId, c => c.Opening)
                : new Dictionary<int, decimal> { [money.MainId] = session.OpeningCash };
            var drops = session.CashDrops.Where(d => !d.IsDeleted)
                .GroupBy(d => money.IdOrMain(d.CurrencyId))
                .ToDictionary(g => g.Key, g => g.Sum(d => d.CurrencyAmount ?? d.Amount));
            rows = money.Kept.Select(c => c.Id).Concat(opening.Keys).Concat(split.Notes.Keys).Concat(drops.Keys).Append(money.MainId).Distinct()
                .Select(id =>
                {
                    decimal o = opening.GetValueOrDefault(id), s = split.Notes.GetValueOrDefault(id), d = drops.GetValueOrDefault(id);
                    return Row(id, o, s, d, o + s - d, null);
                }).ToList();
        }
        return rows.OrderByDescending(r => r.IsMain).ThenBy(r => r.CurrencyId).ToList();
    }

    private static decimal InMain(IEnumerable<DrawerCurrencyCash> rows, Func<DrawerCurrencyCash, decimal> figure, DrawerMoney money)
        => rows.Sum(r => money.ToMain(figure(r), r.CurrencyId));

    public async Task<IReadOnlyList<Currency>> GetDrawerCurrenciesAsync() => (await MoneyAsync()).Kept.ToList();

    public async Task<IReadOnlyList<DrawerCurrencyCash>> GetCashAsync(int sessionId)
    {
        var session = await _sessionRepository.GetSessionWithDetailsAsync(sessionId)
            ?? throw new ArgumentException($"Session {sessionId} not found");
        var money = await MoneyAsync();
        return CashOf(session, session.IsOpen ? await SplitByPaymentAsync(SoldOrders(session), money) : null, money);
    }

    /// <summary>The main currency's amount plus the others, one amount per currency.</summary>
    private static Dictionary<int, decimal> PerCurrency(decimal main, IReadOnlyCollection<DrawerCash>? others, DrawerMoney money)
    {
        var amounts = new Dictionary<int, decimal> { [money.MainId] = main };
        foreach (var other in others ?? [])
        {
            if (money.Find(other.CurrencyId) is null || other.CurrencyId == money.MainId || !amounts.TryAdd(other.CurrencyId, other.Amount))
                throw new ArgumentException($"Currency {other.CurrencyId} cannot be counted in this drawer.", nameof(others));
        }
        return amounts;
    }

    public async Task<CashDrawerSession> OpenDrawerAsync(int userId, decimal openingCash, string? notes = null, IReadOnlyCollection<DrawerCash>? others = null)
    {
        // Check if user already has an open session
        var existingSession = await _sessionRepository.GetOpenSessionByUserIdAsync(userId);
        if (existingSession != null)
        {
            throw new InvalidOperationException($"User {userId} already has an open cash drawer session (ID: {existingSession.Id})");
        }

        var money = await MoneyAsync();
        var floats = PerCurrency(openingCash, others, money);
        var session = new CashDrawerSession(userId, floats.Sum(f => money.ToMain(f.Value, f.Key)), notes) { PcName = _pc?.Name };
        // No currencies at all is a shop that has not been set up (or a test): the session's own figure is the whole count.
        if (money.Main is not null)
            foreach (var (currencyId, amount) in floats)
                session.Counts.Add(new CashDrawerCount { CurrencyId = currencyId, Opening = amount });
        var createdSession = await _sessionRepository.SaveAsync(session);
        
        _logger.LogInformation("Cash drawer opened for user {UserId} with opening cash {OpeningCash}", userId, openingCash);
        return createdSession;
    }

    public async Task<CashDrawerSession> CloseDrawerAsync(int sessionId, decimal actualCash, string? notes = null, IReadOnlyCollection<DrawerCash>? others = null)
    {
        var session = await _sessionRepository.GetSessionWithDetailsAsync(sessionId);
        if (session == null)
        {
            throw new ArgumentException($"Session {sessionId} not found");
        }

        if (!session.IsOpen)
        {
            throw new InvalidOperationException($"Session {sessionId} is already closed");
        }

        var money = await MoneyAsync();
        var counted = PerCurrency(actualCash, others, money);

        // Calculate totals from orders
        var orders = SoldOrders(session);
        var totalSales = orders.Sum(o => money.ToMain(o.TotalAmount, o.CurrencyId));
        var totalTransactions = orders.Count;
        
        var split = await SplitByPaymentAsync(orders, money);

        // Every currency the drawer should hold or that was counted, each against its own count
        var cash = CashOf(session, split, money);
        var expectedCash = InMain(cash, r => r.Expected, money);
        actualCash = counted.Sum(c => money.ToMain(c.Value, c.Key));
        if (money.Main is not null)
        {
            foreach (var id in cash.Select(r => r.CurrencyId).Union(counted.Keys))
            {
                var row = session.Counts.FirstOrDefault(c => c.CurrencyId == id);
                if (row is null) session.Counts.Add(row = new CashDrawerCount { CurrencyId = id });
                var figures = cash.FirstOrDefault(r => r.CurrencyId == id);
                // A session opened before the per-currency count has its float on the session only.
                row.Opening = figures?.Opening ?? 0;
                row.Sales = figures?.Sales ?? 0;
                row.Drops = figures?.Drops ?? 0;
                row.Expected = figures?.Expected ?? 0;
                row.Actual = counted.GetValueOrDefault(id);
            }
        }

        // Get cash drops
        var totalCashDrops = await _cashDropRepository.GetTotalDropsBySessionIdAsync(sessionId);
        
        // Calculate totals (discounts and adjustments from cart data)
        var (totalDiscounts, totalAdjustments) = DiscountsAndAdjustments(orders, money);

        // Update session
        session.ClosedAt = DateTime.UtcNow;
        session.IsOpen = false;
        session.ActualCash = actualCash;
        session.ExpectedCash = expectedCash;
        session.TotalSales = totalSales;
        session.TotalCash = split.Cash;
        session.TotalCard = split.Card;
        session.TotalOtherPayments = split.Other;
        session.TotalTransactions = totalTransactions;
        session.TotalCashDrops = totalCashDrops;
        session.TotalDiscounts = totalDiscounts;
        session.TotalAdjustments = totalAdjustments;
        session.ClosingNotes = notes;
        
        await _sessionRepository.SaveAsync(session);
        
        _logger.LogInformation("Cash drawer closed for session {SessionId}. Expected: {Expected}, Actual: {Actual}, Difference: {Difference}", 
            sessionId, expectedCash, actualCash, session.CashDifference);
        
        return session;
    }

    public async Task<CashDrawerSession?> GetOpenSessionByUserIdAsync(int userId)
    {
        return await _sessionRepository.GetOpenSessionByUserIdAsync(userId);
    }

    public async Task<int?> GetOpenSessionIdByUserIdAsync(int userId)
    {
        return await _sessionRepository.GetOpenSessionIdByUserIdAsync(userId);
    }

    public async Task<CashDrawerSession?> GetSessionWithDetailsAsync(int sessionId)
    {
        return await _sessionRepository.GetSessionWithDetailsAsync(sessionId);
    }

    public async Task<List<CashDrawerSession>> GetSessionHistoryAsync(int userId, DateTime? startDate = null, DateTime? endDate = null)
    {
        return await _sessionRepository.GetSessionsByUserIdAsync(userId, startDate, endDate);
    }

    public async Task<List<CashDrawerSession>> GetAllOpenSessionsAsync()
    {
        return await _sessionRepository.GetAllOpenSessionsAsync();
    }

    public async Task<bool> HasOpenSessionAsync(int userId)
    {
        return await _sessionRepository.HasOpenSessionAsync(userId);
    }

    public async Task<CashDrop> AddCashDropAsync(int sessionId, int userId, decimal amount, string? reason = null, string? notes = null, int? currencyId = null)
    {
        var session = await _sessionRepository.GetByIdAsync(sessionId);
        if (!session.IsOpen)
        {
            throw new InvalidOperationException($"Cannot add cash drop to closed session {sessionId}");
        }

        var money = await MoneyAsync();
        if (currencyId is { } asked && money.Find(asked) is null) throw new ArgumentException($"Currency {asked} not found", nameof(currencyId));
        var inMain = money.ToMain(amount, currencyId);
        var cashDrop = new CashDrop(sessionId, userId, inMain, reason, notes);
        if (money.IdOrMain(currencyId) != money.MainId)
        {
            cashDrop.CurrencyId = currencyId;
            cashDrop.CurrencyAmount = amount;
        }
        var createdDrop = await _cashDropRepository.SaveAsync(cashDrop);
        
        _logger.LogInformation("Cash drop of {Amount} added to session {SessionId} by user {UserId}", amount, sessionId, userId);
        return createdDrop;
    }

    public async Task<List<CashDrop>> GetSessionCashDropsAsync(int sessionId)
    {
        return await _cashDropRepository.GetBySessionIdAsync(sessionId);
    }

    public async Task<decimal> GetTotalCashDropsAsync(int sessionId)
    {
        return await _cashDropRepository.GetTotalDropsBySessionIdAsync(sessionId);
    }

    public async Task<decimal> CalculateExpectedCashAsync(int sessionId)
    {
        var session = await _sessionRepository.GetSessionWithDetailsAsync(sessionId);
        if (session == null)
        {
            throw new ArgumentException($"Session {sessionId} not found");
        }

        // Opening cash + cash sales - cash drops, each currency on its own. Cash sales only: a card, Whish or customer-debt sale never
        // put money in the drawer.
        var money = await MoneyAsync();
        return InMain(CashOf(session, await SplitByPaymentAsync(SoldOrders(session), money), money), r => r.Expected, money);
    }

    public async Task<SessionSummary> GetSessionSummaryAsync(int sessionId)
    {
        var session = await _sessionRepository.GetSessionWithDetailsAsync(sessionId);
        if (session == null)
        {
            throw new ArgumentException($"Session {sessionId} not found");
        }

        var totalCashDrops = await _cashDropRepository.GetTotalDropsBySessionIdAsync(sessionId);
        var money = await MoneyAsync();

        var orders = SoldOrders(session);
        var totalSales = orders.Sum(o => money.ToMain(o.TotalAmount, o.CurrencyId));
        var split = await SplitByPaymentAsync(orders, money);
        var cash = CashOf(session, session.IsOpen ? split : null, money);

        // Calculate discounts and adjustments
        var (totalDiscounts, totalAdjustments) = DiscountsAndAdjustments(orders, money);

        return new SessionSummary
        {
            SessionId = session.Id,
            OpenedAt = session.OpenedAt,
            ClosedAt = session.ClosedAt,
            OpeningCash = session.OpeningCash,
            TotalCashSales = split.Cash,
            TotalCardSales = split.Card,
            TotalOtherSales = split.Other,
            TotalCashDrops = totalCashDrops,
            ExpectedCash = session.IsOpen ? InMain(cash, r => r.Expected, money) : session.ExpectedCash ?? 0m,
            ActualCash = session.ActualCash,
            CashDifference = session.CashDifference,
            TotalTransactions = orders.Count,
            TotalSales = totalSales,
            TotalDiscounts = totalDiscounts,
            TotalAdjustments = totalAdjustments,
            Cash = cash,
        };
    }

    public async Task<ZReport> GenerateZReportAsync(int sessionId)
    {
        var session = await _sessionRepository.GetSessionWithDetailsAsync(sessionId);
        if (session == null)
        {
            throw new ArgumentException($"Session {sessionId} not found");
        }

        if (session.IsOpen)
        {
            throw new InvalidOperationException($"Cannot generate Z-Report for open session {sessionId}");
        }

        var cashDrops = await _cashDropRepository.GetBySessionIdAsync(sessionId);
        var orders = session.Orders.ToList();
        var numbers = await _orderRepository.GetNumbersAsync(orders.Select(o => o.Id));
        var money = await MoneyAsync();
        var methods = (await SplitByPaymentAsync(orders, money)).MethodByOrder;

        var report = new ZReport
        {
            SessionId = session.Id,
            CashierName = session.User != null
                ? $"{session.User.FirstName} {session.User.LastName}".Trim()
                : string.Empty,
            PcName = session.PcName,
            OpenedAt = session.OpenedAt,
            ClosedAt = session.ClosedAt!.Value,
            OpeningCash = session.OpeningCash,
            ClosingCash = session.ActualCash!.Value,
            TotalTransactions = session.TotalTransactions!.Value,
            TotalSales = session.TotalSales!.Value,
            TotalDiscounts = session.TotalDiscounts!.Value,
            TotalAdjustments = session.TotalAdjustments!.Value,
            NetSales = session.TotalSales!.Value - session.TotalDiscounts!.Value,
            CashSales = session.TotalCash!.Value,
            CardSales = session.TotalCard!.Value,
            OtherPayments = session.TotalOtherPayments!.Value,
            TotalCashDrops = session.TotalCashDrops!.Value,
            CashDropCount = cashDrops.Count,
            ExpectedCash = session.ExpectedCash!.Value,
            ActualCash = session.ActualCash!.Value,
            CashDifference = session.CashDifference!.Value,
            Cash = CashOf(session, split: null, money),
            MainCode = money.Main?.Code ?? string.Empty,
            MainNotation = money.Main?.Notation ?? "$",
            Orders = orders.Select(o => new ZReportOrder
            {
                OrderId = o.Id,
                OrderNumber = numbers[o.Id],
                OrderDate = o.OrderDate,
                CustomerName = o.Customer != null
                    ? $"{o.Customer.FirstName} {o.Customer.LastName}".Trim()
                    : "Walk-in",
                TotalAmount = o.TotalAmount,
                CurrencyCode = money.Find(money.IdOrMain(o.CurrencyId))?.Code ?? string.Empty,
                CurrencyNotation = money.Find(money.IdOrMain(o.CurrencyId))?.Notation ?? "$",
                PaymentMethod = methods.GetValueOrDefault(o.Id) ?? "Cash"
            }).ToList(),
            CashDrops = cashDrops.Select(cd => new ZReportCashDrop
            {
                Id = cd.Id,
                DroppedAt = cd.DroppedAt,
                Amount = cd.CurrencyAmount ?? cd.Amount,
                CurrencyCode = money.Find(money.IdOrMain(cd.CurrencyId))?.Code ?? string.Empty,
                CurrencyNotation = money.Find(money.IdOrMain(cd.CurrencyId))?.Notation ?? "$",
                Reason = cd.Reason,
                Notes = cd.Notes
            }).ToList()
        };
        
        return report;
    }
}

