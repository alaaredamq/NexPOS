using Core.Time;
using Application.DTOs.Reports;
using Application.IServices.Reports;
using Application.Services.Products;
using Core.Entities.Sales;
using Core.Enum;
using Core.IRepositories.Sales;
using Core.IRepositories.Inventory;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Reports
{
    /// <summary>
    /// The sales figures of the reports and the dashboard. Every amount is in the shop's main currency, at today's rates through USD - the same
    /// conversion as the profit and loss: an order's total and its lines' prices from the order's currency (the till stores a line at the
    /// price the cart showed), a product's cost from the product's currency. Before, amounts of different currencies were simply added (a sale
    /// in lira added lira to dollars).
    /// </summary>
    public class SalesReportService : ISalesReportService
    {
        private readonly IOrderRepository _orderRepository;
        private readonly ICartRepository _cartRepository;
        private readonly ErpDbContext _db;

        public SalesReportService(IOrderRepository orderRepository, ICartRepository cartRepository, ErpDbContext db)
        {
            _orderRepository = orderRepository;
            _cartRepository = cartRepository;
            _db = db;
        }

        /// <summary>Converts an amount of the given currency into the main currency (the default one, else the first).</summary>
        private delegate decimal ToMain(decimal amount, int currencyId);

        private async Task<ToMain> ConverterAsync()
        {
            var currencies = await _db.Currencies.AsNoTracking().ToListAsync();
            var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).FirstOrDefault();
            if (main is null) return (amount, _) => amount;
            var byId = currencies.ToDictionary(c => c.Id);
            return (amount, currencyId) => byId.TryGetValue(currencyId, out var from) && from.RateToUSD > 0 ? PriceRules.ConvertViaUsd(amount, from, main) : amount;
        }

        /// <summary>A line's value in the main currency: its price is in its order's currency, its cost in its product's.</summary>
        private sealed class LineValues(ToMain toMain, IEnumerable<Order> orders)
        {
            private readonly Dictionary<int, int> _currencyOfCart = orders.GroupBy(o => o.CartId).ToDictionary(g => g.Key, g => g.First().CurrencyId);

            private int PriceCurrency(Core.Entities.Inventory.CartItem line) => _currencyOfCart.GetValueOrDefault(line.CartId, line.Product.CurrencyId);

            public decimal Revenue(Core.Entities.Inventory.CartItem line) => toMain(line.TotalPrice, PriceCurrency(line));

            public decimal UnitPrice(Core.Entities.Inventory.CartItem line) => toMain(line.UnitPrice, PriceCurrency(line));

            /// <summary>Same rule as the dashboard's profit: a weighed line counts its weight or volume, a piece line its quantity. Null without a cost price.</summary>
            public decimal? Profit(Core.Entities.Inventory.CartItem line)
            {
                if (line.Product.CostPrice is not { } cost) return null;
                var units = line.WeightOrVolume is { } wv && wv > 0 ? wv : line.Quantity;
                return toMain(line.UnitPrice * units, PriceCurrency(line)) - toMain(cost * units, line.Product.CurrencyId);
            }
        }

        /// <summary>Orders that count as sales: not deleted, not cancelled, not returned.</summary>
        private async Task<List<Order>> OrdersAsync(DateTime fromUtc, DateTime toUtc)
            => (await _orderRepository.GetAllAsync(o =>
                o.OrderDate >= fromUtc &&
                o.OrderDate <= toUtc &&
                !o.IsDeleted &&
                o.Status != (int)OrderStatus.Cancelled && o.Status != (int)OrderStatus.Returned)).ToList();

        public async Task<SalesReportDTO> GetSalesReportAsync(SalesReportRequest request)
        {
            // The request dates are local calendar days (as picked on screen); orders are stored in UTC.
            var (fromUtc, toUtc) = AppTime.LocalDayRangeToUtc(request.StartDate, request.EndDate);
            var orders = await OrdersAsync(fromUtc, toUtc);
            var toMain = await ConverterAsync();

            var totalSales = orders.Sum(o => toMain(o.TotalAmount, o.CurrencyId));
            var totalOrders = orders.Count;
            var averageOrderValue = totalOrders > 0 ? totalSales / totalOrders : 0;

            var cartItems = await LoadCartsAsync(orders.Select(o => o.CartId).ToList());
            var allCartItems = cartItems.SelectMany(c => c.CartItems).ToList();
            var values = new LineValues(toMain, orders);

            return new SalesReportDTO
            {
                // Echo the picked LOCAL days back marked as Local, so they serialize with an offset and the
                // page shows the same day (an Unspecified end-of-day would be read as UTC and roll into tomorrow).
                StartDate = DateTime.SpecifyKind(request.StartDate, DateTimeKind.Local),
                EndDate = DateTime.SpecifyKind(request.EndDate, DateTimeKind.Local),
                TotalSales = totalSales,
                TotalProfit = allCartItems.Sum(ci => values.Profit(ci) ?? 0),
                TotalOrders = totalOrders,
                AverageOrderValue = averageOrderValue,
                TotalItemsSold = allCartItems.Sum(ci => ci.Quantity),
                DailySales = request.ReportType == "daily" ? DailySales(orders, toMain) : new List<DailySalesDTO>(),
                TopProducts = request.IncludeProductDetails ? TopProducts(allCartItems, values) : new List<TopProductDTO>(),
                CategorySales = request.IncludeCategoryBreakdown ? CategorySales(orders, allCartItems, values) : new List<CategorySalesDTO>(),
                PaymentMethodSales = request.IncludePaymentMethodBreakdown ? PaymentMethodSales(orders, toMain) : new List<PaymentMethodSalesDTO>()
            };
        }

        public async Task<SalesReportDTO> GetDailySalesReportAsync(DateTime date)
        {
            var startDate = date.Date;
            var endDate = startDate.AddDays(1).AddTicks(-1);

            var request = new SalesReportRequest
            {
                StartDate = startDate,
                EndDate = endDate,
                ReportType = "daily"
            };

            return await GetSalesReportAsync(request);
        }

        public async Task<SalesReportDTO> GetMonthlySalesReportAsync(int year, int month)
        {
            var startDate = new DateTime(year, month, 1);
            var endDate = startDate.AddMonths(1).AddTicks(-1);

            var request = new SalesReportRequest
            {
                StartDate = startDate,
                EndDate = endDate,
                ReportType = "monthly"
            };

            return await GetSalesReportAsync(request);
        }

        public async Task<SalesReportDTO> GetYearlySalesReportAsync(int year)
        {
            var startDate = new DateTime(year, 1, 1);
            var endDate = new DateTime(year + 1, 1, 1).AddTicks(-1);

            var request = new SalesReportRequest
            {
                StartDate = startDate,
                EndDate = endDate,
                ReportType = "yearly"
            };

            return await GetSalesReportAsync(request);
        }

        public async Task<List<DailySalesDTO>> GetSalesTrendAsync(DateTime startDate, DateTime endDate)
            => DailySales(await OrdersAsync(startDate, endDate), await ConverterAsync());

        public async Task<List<TopProductDTO>> GetTopProductsAsync(DateTime startDate, DateTime endDate, int limit = 10)
        {
            var orders = await OrdersAsync(startDate, endDate);
            var cartItems = await LoadCartsAsync(orders.Select(o => o.CartId).ToList());
            return TopProducts(cartItems.SelectMany(c => c.CartItems).ToList(), new LineValues(await ConverterAsync(), orders), limit);
        }

        public async Task<List<CategorySalesDTO>> GetCategorySalesAsync(DateTime startDate, DateTime endDate)
        {
            var orders = await OrdersAsync(startDate, endDate);
            var cartItems = await LoadCartsAsync(orders.Select(o => o.CartId).ToList());
            return CategorySales(orders, cartItems.SelectMany(c => c.CartItems).ToList(), new LineValues(await ConverterAsync(), orders));
        }

        public async Task<decimal> GetTotalSalesAsync(DateTime startDate, DateTime endDate)
        {
            var toMain = await ConverterAsync();
            return (await OrdersAsync(startDate, endDate)).Sum(o => toMain(o.TotalAmount, o.CurrencyId));
        }

        public async Task<decimal> GetTotalProfitAsync(DateTime startDate, DateTime endDate)
        {
            var orders = await OrdersAsync(startDate, endDate);
            var cartIds = orders.Select(o => o.CartId).ToList();
            var values = new LineValues(await ConverterAsync(), orders);

            // Summed here, not in SQL: SQLite cannot aggregate a decimal column.
            var lines = await _cartRepository.GetAllQueryable(c => cartIds.Contains(c.Id))
                .SelectMany(c => c.CartItems)
                .Where(ci => ci.Product.CostPrice != null)
                .Include(ci => ci.Product)
                .ToListAsync();

            return lines.Sum(l => values.Profit(l) ?? 0);
        }

        public async Task<int> GetTotalOrdersAsync(DateTime startDate, DateTime endDate)
            => (await OrdersAsync(startDate, endDate)).Count;

        public async Task<decimal> GetAverageOrderValueAsync(DateTime startDate, DateTime endDate)
        {
            var orders = await OrdersAsync(startDate, endDate);
            var toMain = await ConverterAsync();
            return orders.Count > 0 ? orders.Sum(o => toMain(o.TotalAmount, o.CurrencyId)) / orders.Count : 0;
        }

        /// <summary>
        /// The carts of the orders with their lines, products and categories. A plain GetAllAsync loads the carts only: the lines then stay empty,
        /// so items sold, top products and category sales were always zero / empty. Revenue per line is CartItem.TotalPrice (weight x price for
        /// weighed products), in the product's currency.
        /// </summary>
        private async Task<List<Core.Entities.Inventory.Cart>> LoadCartsAsync(List<int> cartIds)
            => await _cartRepository.GetAllQueryable(c => cartIds.Contains(c.Id))
                .Include(c => c.CartItems)
                .ThenInclude(ci => ci.Product)
                .ThenInclude(p => p.Category)
                .ToListAsync();

        private static List<DailySalesDTO> DailySales(IEnumerable<Order> orders, ToMain toMain)
            => orders
                .GroupBy(o => o.OrderDate.UtcToLocal().Date) // local day, not UTC day
                .Select(g => new DailySalesDTO
                {
                    Date = g.Key,
                    Sales = g.Sum(o => toMain(o.TotalAmount, o.CurrencyId)),
                    Orders = g.Count(),
                    ItemsSold = 0 // We'll calculate this separately if needed
                })
                .OrderBy(d => d.Date)
                .ToList();

        private static List<TopProductDTO> TopProducts(IEnumerable<Core.Entities.Inventory.CartItem> cartItems, LineValues values, int limit = 10)
            => cartItems
                .GroupBy(ci => new { ci.ProductId, ci.Product.Name })
                .Select(g => new TopProductDTO
                {
                    ProductId = g.Key.ProductId,
                    ProductName = g.Key.Name ?? "Unknown Product",
                    QuantitySold = g.Sum(ci => ci.Quantity),
                    TotalRevenue = g.Sum(values.Revenue),
                    AveragePrice = g.Average(values.UnitPrice)
                })
                .OrderByDescending(p => p.QuantitySold)
                .Take(limit)
                .ToList();

        private static List<CategorySalesDTO> CategorySales(IReadOnlyCollection<Order> orders, IEnumerable<Core.Entities.Inventory.CartItem> cartItems, LineValues values)
        {
            var categorySales = cartItems
                .Where(ci => ci.Product.Category != null)
                .GroupBy(ci => new { ci.Product.Category.Id, ci.Product.Category.Name })
                .Select(g => new CategorySalesDTO
                {
                    CategoryId = g.Key.Id,
                    CategoryName = g.Key.Name ?? "Unknown Category",
                    TotalSales = g.Sum(values.Revenue),
                    TotalOrders = orders.Count
                })
                .OrderByDescending(c => c.TotalSales)
                .ToList();

            var totalSales = categorySales.Sum(c => c.TotalSales);

            foreach (var category in categorySales)
            {
                category.Percentage = totalSales > 0 ? (category.TotalSales / totalSales) * 100 : 0;
            }

            return categorySales;
        }

        private static List<PaymentMethodSalesDTO> PaymentMethodSales(IReadOnlyCollection<Order> orders, ToMain toMain)
        {
            // Since the Order entity doesn't have payment method info, we'll create a default entry
            // In a real implementation, you would need to add payment method tracking to orders
            return new List<PaymentMethodSalesDTO>
            {
                new PaymentMethodSalesDTO
                {
                    PaymentMethodId = 1,
                    PaymentMethodName = "Cash",
                    TotalSales = orders.Sum(o => toMain(o.TotalAmount, o.CurrencyId)),
                    TotalOrders = orders.Count,
                    Percentage = 100
                }
            };
        }
    }
}
