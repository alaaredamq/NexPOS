using System.Globalization;
using System.Text;
using Application.IServices.Settings;
using Application.Services.Reports;
using Core.Time;
using Web.Api.Orders;
using Web.Api.Reports.Contracts;

namespace Web.Api.Reports;

public interface IProductReportApiService
{
    /// <summary>Null for an unknown product.</summary>
    Task<ProductReportDto?> ReportAsync(int productId, DateOnly from, DateOnly to);

    /// <summary>The summary, the stock movement, then every sale line and purchase line. Null for an unknown product.</summary>
    Task<(byte[] Csv, string FileName)?> CsvAsync(int productId, DateOnly from, DateOnly to);
}

public sealed class ProductReportApiService(IProductReportService reports, IStoreSettingsService store) : IProductReportApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private async Task<ProductReport?> BuildAsync(int productId, DateOnly from, DateOnly to)
    {
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(from, to);
        return await reports.BuildAsync(productId, fromUtc!.Value, toUtc!.Value);
    }

    public async Task<ProductReportDto?> ReportAsync(int productId, DateOnly from, DateOnly to)
    {
        if (await BuildAsync(productId, from, to) is not { } p) return null;
        return new ProductReportDto
        {
            From = Iso(from),
            To = Iso(to),
            ProductId = p.ProductId,
            Name = p.Name,
            Barcode = p.Barcode,
            Unit = p.Unit,
            Category = p.Category,
            StockNow = p.StockNow,
            CurrencyCode = p.CurrencyCode,
            CurrencyNotation = p.CurrencyNotation,
            Receipts = p.Receipts,
            QuantitySold = p.QuantitySold,
            SalesInclVat = p.SalesInclVat,
            Vat = p.Vat,
            NetSales = p.NetSales,
            CostOfGoods = p.CostOfGoods,
            Profit = p.Profit,
            MarginPercent = p.MarginPercent,
            AveragePrice = p.AveragePrice,
            EstimatedCostLines = p.EstimatedCostLines,
            MissingCostLines = p.MissingCostLines,
            Stock = new ProductStockMovementDto
            {
                Opening = p.Stock.Opening,
                Received = p.Stock.Received,
                Sold = p.Stock.Sold,
                Returned = p.Stock.Returned,
                AdjustedIn = p.Stock.AdjustedIn,
                AdjustedOut = p.Stock.AdjustedOut,
                Closing = p.Stock.Closing,
            },
            Days = p.Days.Select(d => new ProductSalesDayDto { Date = d.Date, Quantity = d.Quantity, NetSales = d.NetSales }).ToList(),
            SaleLineCount = p.SaleLineCount,
            SaleLines = p.SaleLines.Select(l => new ProductSaleLineDto
            {
                ReceiptId = l.ReceiptId,
                ReceiptNumber = l.ReceiptNumber,
                Date = DateTime.SpecifyKind(l.DateUtc, DateTimeKind.Utc),
                Customer = l.Customer,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                Total = l.Total,
                CurrencyNotation = l.CurrencyNotation,
            }).ToList(),
            PurchaseLines = p.PurchaseLines.Select(l => new ProductPurchaseLineDto
            {
                PurchaseId = l.PurchaseId,
                Number = l.Number,
                Date = DateTime.SpecifyKind(l.DateUtc, DateTimeKind.Utc),
                Supplier = l.Supplier,
                Quantity = l.Quantity,
                UnitCost = l.UnitCost,
                Total = l.Total,
                CurrencyNotation = l.CurrencyNotation,
            }).ToList(),
        };
    }

    public async Task<(byte[] Csv, string FileName)?> CsvAsync(int productId, DateOnly from, DateOnly to)
    {
        if (await BuildAsync(productId, from, to) is not { } p) return null;
        var settings = await store.GetStoreSettingsAsync();
        var csv = new StringBuilder();
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(CsvCell.Quote))).Append("\r\n");

        Row("Product report", settings.StoreName);
        Row("Product", p.Name, p.Barcode ?? "");
        Row("Period", Iso(from), Iso(to));
        Row("Currency", p.CurrencyCode);
        Row();
        Row("Receipts", p.Receipts.ToString(Inv));
        Row("Quantity sold", Number(p.QuantitySold));
        Row("Sales incl. VAT", Number(p.SalesInclVat));
        Row("VAT", Number(p.Vat));
        Row("Net sales", Number(p.NetSales));
        Row("Cost of goods sold", Number(p.CostOfGoods));
        Row("Profit", Number(p.Profit));
        Row("Margin %", p.MarginPercent is { } m ? Number(m) : "");
        Row();
        Row("Stock at start", Number(p.Stock.Opening));
        Row("Received", Number(p.Stock.Received));
        Row("Sold", Number(-p.Stock.Sold));
        Row("Returned from sales", Number(p.Stock.Returned));
        Row("Added by hand", Number(p.Stock.AdjustedIn));
        Row("Removed by hand", Number(-p.Stock.AdjustedOut));
        Row("Stock at end", Number(p.Stock.Closing));
        Row();
        Row("Date", "Receipt", "Customer", "Quantity", "Unit price", "Total", "Currency");
        foreach (var l in p.SaleLines)
            Row(Local(l.DateUtc), l.ReceiptNumber, l.Customer ?? "", Number(l.Quantity), Number(l.UnitPrice), Number(l.Total), l.CurrencyNotation);
        Row();
        Row("Date", "Purchase", "Supplier", "Quantity", "Unit cost", "Total", "Currency");
        foreach (var l in p.PurchaseLines)
            Row(Local(l.DateUtc), l.Number, l.Supplier, Number(l.Quantity), Number(l.UnitCost), Number(l.Total), l.CurrencyNotation);

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return (bytes, $"product-report_{p.ProductId}_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", Inv);

    private static string Local(DateTime utc) => utc.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv);

    private static string Number(decimal value) => value.ToString("0.###", Inv);
}
