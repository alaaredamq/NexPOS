using System.Globalization;
using System.Text;
using Application.DTOs.Reports;
using Application.IServices.Base;
using Application.IServices.Reports;
using Application.IServices.Sales;
using Application.Services.Printing;
using Application.Services.Sales;
using Core.Auditing;
using Core.Printing;
using Core.Time;
using Web.Api.Reports.Contracts;
using static Web.Helpers.CurrencyHelper;

namespace Web.Api.Reports;

/// <summary>Quotes one CSV cell.</summary>
public static class CsvCell
{
    /// <summary>Quoted; a leading = + - @ is defused so a product named "=cmd()" is text in Excel, not a formula (a plain negative number stays a number).</summary>
    public static string Quote(string value)
    {
        if (value.Length > 0 && (value[0] is '=' or '+' or '@' || value[0] == '-' && (value.Length == 1 || !char.IsDigit(value[1])))) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}

public interface IReportsApiService
{
    Task<ReportsSummaryDto> SummaryAsync();

    Task<SalesReportDto> SalesAsync(DateOnly from, DateOnly to);

    /// <summary>The report as a UTF-8 CSV (with a byte-order mark so Excel reads Arabic names).</summary>
    Task<byte[]> CsvAsync(DateOnly from, DateOnly to);

    Task<(byte[] Pdf, string FileName)> PdfAsync(DateOnly from, DateOnly to);
}

/// <summary>
/// The sales figures of the old Reports pages, through the same <see cref="ISalesReportService"/> (same order filter: not deleted, not cancelled,
/// not returned; same local-day to UTC conversion). Two things are new: the payment-method split comes from the receipts (the old service
/// answered "100% Cash" for everything), and days without sales are listed with zero so a chart has no gaps. Returns (credit notes) are taken
/// off on the day they are made, like the VAT return and the profit and loss: sales, profit, items, products and categories. The payment
/// methods stay what came in. Every amount is in the main currency (the default one): sales, returns and payments are converted from their own
/// currency through USD at today's rates, as the profit and loss does.
/// </summary>
public sealed class ReportsApiService : IReportsApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly ISalesReportService _report;
    private readonly IReceiptService _receipts;
    private readonly ICurrencyService _currencies;
    private readonly IThermalPrinterService _printer;
    private readonly IAuditTrail _audit;
    private readonly ICreditNoteService _returns;

    public ReportsApiService(ISalesReportService report, IReceiptService receipts, ICurrencyService currencies, IThermalPrinterService printer, IAuditTrail audit,
        ICreditNoteService returns)
    {
        _returns = returns;
        _report = report;
        _receipts = receipts;
        _currencies = currencies;
        _printer = printer;
        _audit = audit;
    }

    public async Task<ReportsSummaryDto> SummaryAsync()
    {
        // Today / this month / this year are LOCAL calendar periods; their edges are converted to UTC for the query (as the old controller did).
        var today = DateTime.Now.Date;
        var month = new DateTime(today.Year, today.Month, 1);
        var year = new DateTime(today.Year, 1, 1);

        var todayPeriod = await PeriodAsync(today, today.AddDays(1));
        var monthPeriod = await PeriodAsync(month, month.AddMonths(1));
        var yearPeriod = await PeriodAsync(year, year.AddYears(1));

        return new ReportsSummaryDto
        {
            CurrencyNotation = await NotationAsync(),
            Today = todayPeriod,
            ThisMonth = monthPeriod,
            ThisYear = yearPeriod,
            AverageOrderValue = monthPeriod.Orders > 0 ? monthPeriod.Sales / monthPeriod.Orders : 0,
        };
    }

    private async Task<SalesPeriodDto> PeriodAsync(DateTime startLocal, DateTime endLocalExclusive)
    {
        var start = startLocal.LocalToUtc();
        var end = endLocalExclusive.LocalToUtc().AddTicks(-1);
        var returned = await _returns.ReturnedLinesAsync(start, end);
        return new SalesPeriodDto
        {
            Sales = await _report.GetTotalSalesAsync(start, end) - returned.Sum(l => l.Amount),
            Profit = await _report.GetTotalProfitAsync(start, end) - returned.Sum(l => l.ProfitTakenBack ?? 0),
            Orders = await _report.GetTotalOrdersAsync(start, end),
        };
    }

    public async Task<SalesReportDto> SalesAsync(DateOnly from, DateOnly to)
    {
        var request = new SalesReportRequest
        {
            StartDate = from.ToDateTime(TimeOnly.MinValue),
            EndDate = to.ToDateTime(TimeOnly.MinValue),
            ReportType = "daily",
            IncludeProductDetails = true,
            IncludeCategoryBreakdown = true,
            IncludePaymentMethodBreakdown = false, // computed below from the receipts
        };
        var report = await _report.GetSalesReportAsync(request);
        var (fromUtc, toUtc) = AppTime.LocalDayRangeToUtc(request.StartDate, request.EndDate);
        var returned = await _returns.ReturnedLinesAsync(fromUtc, toUtc);

        // A return counts on the day it was made; pieces only for lines sold by the piece (a weighed line's quantity is its weight).
        static decimal Pieces(ReturnedLine l) => l.ByMeasure ? 0 : l.Quantity;
        var returnsByDay = returned.GroupBy(l => DateOnly.FromDateTime(l.CreditDateUtc.UtcToLocal())).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
        var returnsByProduct = returned.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => (Amount: g.Sum(l => l.Amount), Pieces: g.Sum(Pieces)));
        var returnsByCategory = returned.Where(l => l.CategoryId is not null).GroupBy(l => l.CategoryId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));

        var salesByDay = report.DailySales.ToDictionary(d => DateOnly.FromDateTime(d.Date), d => d);
        var daily = new List<SalesReportDayDto>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            salesByDay.TryGetValue(day, out var found);
            var back = returnsByDay.GetValueOrDefault(day);
            daily.Add(new SalesReportDayDto { Date = Iso(day), Sales = (found?.Sales ?? 0) - back, Returns = back, Orders = found?.Orders ?? 0 });
        }

        var gross = report.TotalSales;
        var returns = returned.Sum(l => l.Amount);
        var net = gross - returns;

        var products = report.TopProducts
            .Select(p =>
            {
                var back = returnsByProduct.GetValueOrDefault(p.ProductId);
                return new SalesReportProductDto
                {
                    ProductId = p.ProductId, Name = p.ProductName, QuantitySold = p.QuantitySold - back.Pieces, Revenue = p.TotalRevenue - back.Amount, AveragePrice = p.AveragePrice,
                };
            })
            .Where(p => p.QuantitySold > 0 || p.Revenue > 0)
            .OrderByDescending(p => p.QuantitySold)
            .ToList();

        var categories = report.CategorySales
            .Select(c => (c.CategoryId, Name: c.CategoryName, Sales: c.TotalSales - returnsByCategory.GetValueOrDefault(c.CategoryId)))
            .Where(c => c.Sales > 0)
            .OrderByDescending(c => c.Sales)
            .ToList();
        var categorised = categories.Sum(c => c.Sales);

        return new SalesReportDto
        {
            From = Iso(from),
            To = Iso(to),
            CurrencyNotation = await NotationAsync(),
            GrossSales = gross,
            Returns = returns,
            TotalSales = net,
            TotalProfit = report.TotalProfit - returned.Sum(l => l.ProfitTakenBack ?? 0),
            TotalOrders = report.TotalOrders,
            AverageOrderValue = report.TotalOrders > 0 ? net / report.TotalOrders : 0,
            TotalItemsSold = report.TotalItemsSold - returned.Sum(Pieces),
            Daily = daily,
            TopProducts = products,
            Categories = categories
                .Select(c => new SalesReportCategoryDto { CategoryId = c.CategoryId, Name = c.Name, Sales = c.Sales, Percentage = categorised > 0 ? c.Sales / categorised * 100 : 0 })
                .ToList(),
            PaymentMethods = await PaymentMethodsAsync(from, to),
        };
    }

    /// <summary>Receipt totals per payment method over the range (void receipts - a cancelled sale's - are left out), in the main currency.</summary>
    private async Task<IReadOnlyList<SalesReportPaymentDto>> PaymentMethodsAsync(DateOnly from, DateOnly to)
    {
        var (fromUtc, toUtc) = AppTime.LocalDayRangeToUtc(from.ToDateTime(TimeOnly.MinValue), to.ToDateTime(TimeOnly.MinValue));
        var receipts = (await _receipts.GetReceiptsByDateRangeAsync(fromUtc, toUtc)).Where(r => !r.IsVoid).ToList();

        var currencies = await _currencies.GetAllAsync();
        var main = currencies.FirstOrDefault(c => c.IsDefault) ?? currencies.OrderBy(c => c.Id).FirstOrDefault();
        decimal ToMain(decimal amount, int currencyId)
            => main is not null && currencies.FirstOrDefault(c => c.Id == currencyId) is { RateToUSD: > 0 } currency
                ? Application.Services.Products.PriceRules.ConvertViaUsd(amount, currency, main)
                : amount;

        // A receipt settled more than one way (part paid now, the rest on the customer's account) counts each payment line under its
        // own method, and once under each; any other receipt counts its whole total under its method.
        var parts = receipts.SelectMany(r =>
        {
            var payments = (r.ReceiptPayments ?? []).Where(p => !p.IsDeleted).ToList();
            return payments.Count > 1
                ? payments.Select(p => (p.PaymentMethodId, Name: p.PaymentMethod?.Name ?? string.Empty, Amount: ToMain(p.Amount, r.CurrencyId), ReceiptId: r.Id))
                : [(r.PaymentMethodId, Name: r.PaymentMethod?.Name ?? string.Empty, Amount: ToMain(r.TotalAmount, r.CurrencyId), ReceiptId: r.Id)];
        });

        var groups = parts
            .GroupBy(p => (p.PaymentMethodId, p.Name))
            .Select(g => (g.Key.PaymentMethodId, g.Key.Name, Sales: g.Sum(p => p.Amount), Count: g.Select(p => p.ReceiptId).Distinct().Count()))
            .OrderByDescending(g => g.Sales)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var total = groups.Sum(g => g.Sales);

        return groups
            .Select(g => new SalesReportPaymentDto
            {
                PaymentMethodId = g.PaymentMethodId,
                Name = g.Name,
                Sales = g.Sales,
                Receipts = g.Count,
                Percentage = total > 0 ? g.Sales / total * 100 : 0,
            })
            .ToList();
    }

    // ---- export -------------------------------------------------------------------------------------------------

    public async Task<byte[]> CsvAsync(DateOnly from, DateOnly to)
    {
        var report = await SalesAsync(from, to);
        var csv = new StringBuilder();

        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(CsvCell.Quote))).Append("\r\n");

        Row("Sales report", report.From, report.To);
        Row("Currency", report.CurrencyNotation);
        Row("Sales before returns", Number(report.GrossSales));
        Row("Returns", Number(report.Returns));
        Row("Total sales", Number(report.TotalSales));
        Row("Total profit", Number(report.TotalProfit));
        Row("Orders", report.TotalOrders.ToString(Inv));
        Row("Average order value", Number(report.AverageOrderValue));
        Row("Items sold", Number(report.TotalItemsSold));

        csv.Append("\r\n");
        Row("Date", "Sales", "Returns", "Orders");
        foreach (var d in report.Daily) Row(d.Date, Number(d.Sales), Number(d.Returns), d.Orders.ToString(Inv));

        csv.Append("\r\n");
        Row("Product", "Quantity sold", "Revenue", "Average price");
        foreach (var p in report.TopProducts) Row(p.Name, Number(p.QuantitySold), Number(p.Revenue), Number(p.AveragePrice));

        csv.Append("\r\n");
        Row("Category", "Sales", "Share %");
        foreach (var c in report.Categories) Row(c.Name, Number(c.Sales), Number(c.Percentage));

        csv.Append("\r\n");
        Row("Payment method", "Sales", "Receipts", "Share %");
        foreach (var m in report.PaymentMethods) Row(m.Name, Number(m.Sales), m.Receipts.ToString(Inv), Number(m.Percentage));

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    public async Task<(byte[] Pdf, string FileName)> PdfAsync(DateOnly from, DateOnly to)
    {
        var report = await SalesAsync(from, to);
        string Money(decimal amount) => FormatCurrency(amount, report.CurrencyNotation);

        var document = ReportDocuments.SalesReport(
            report.From,
            report.To,
            new (string, string)[]
            {
                ("Sales before returns", Money(report.GrossSales)),
                ("Returns", Money(report.Returns)),
                ("Total sales", Money(report.TotalSales)),
                ("Total profit", Money(report.TotalProfit)),
                ("Orders", report.TotalOrders.ToString(Inv)),
                ("Average order", Money(report.AverageOrderValue)),
                ("Items sold", report.TotalItemsSold.ToString("0.###", Inv)),
            },
            new[]
            {
                new ReportSection("TOP PRODUCTS", report.TopProducts.Select(p => (p.Name, $"{p.QuantitySold.ToString("0.###", Inv)} x = {Money(p.Revenue)}")).ToList()),
                new ReportSection("CATEGORIES", report.Categories.Select(c => (c.Name, $"{Money(c.Sales)} ({c.Percentage.ToString("0.#", Inv)}%)")).ToList()),
                new ReportSection("PAYMENT METHODS", report.PaymentMethods.Select(m => (m.Name, $"{Money(m.Sales)} ({m.Percentage.ToString("0.#", Inv)}%)")).ToList()),
                new ReportSection("DAILY", report.Daily.Where(d => d.Orders > 0 || d.Returns != 0).Select(d => (d.Date, $"{d.Orders.ToString(Inv)} / {Money(d.Sales)}")).ToList()),
            });

        var pdf = _printer.GeneratePdf(document, PdfPaper.A4);
        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length });
        return (pdf, $"{document.FileName}.pdf");
    }

    // ---- helpers ------------------------------------------------------------------------------------------------

    private async Task<string> NotationAsync() => (await _currencies.GetDefaultAsync())?.Notation ?? "$";

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", Inv);

    private static string Number(decimal value) => value.ToString("0.##", Inv);
}
