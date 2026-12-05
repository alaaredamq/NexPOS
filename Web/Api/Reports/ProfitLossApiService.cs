using System.Globalization;
using System.Text;
using Application.IServices.Settings;
using Application.Services.Reports;
using Web.Api.Orders;
using Web.Api.Reports.Contracts;

namespace Web.Api.Reports;

public interface IProfitLossApiService
{
    Task<ProfitLossDto> ReportAsync(DateOnly from, DateOnly to);

    /// <summary>The statement as a CSV: the lines of the statement, the expenses by category, then the months.</summary>
    Task<byte[]> CsvAsync(DateOnly from, DateOnly to);
}

public sealed class ProfitLossApiService(IProfitLossService profitLoss, IStoreSettingsService store) : IProfitLossApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private async Task<ProfitLoss> BuildAsync(DateOnly from, DateOnly to)
    {
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(from, to);
        return await profitLoss.BuildAsync(fromUtc!.Value, toUtc!.Value);
    }

    public async Task<ProfitLossDto> ReportAsync(DateOnly from, DateOnly to)
    {
        var p = await BuildAsync(from, to);
        return new ProfitLossDto
        {
            From = Iso(from),
            To = Iso(to),
            CurrencyCode = p.CurrencyCode,
            CurrencyNotation = p.CurrencyNotation,
            SalesCount = p.SalesCount,
            SalesInclVat = p.SalesInclVat,
            Returns = p.Returns,
            Vat = p.Vat,
            NetSales = p.NetSales,
            Discounts = p.Discounts,
            CostOfGoods = p.CostOfGoods,
            GrossProfit = p.GrossProfit,
            GrossMarginPercent = p.NetSales > 0 ? Math.Round(p.GrossProfit / p.NetSales * 100m, 1) : 0,
            Expenses = p.Expenses,
            NetProfit = p.NetProfit,
            ExpensesByCategory = p.ExpensesByCategory.Select(c => new ProfitLossCategoryDto { Category = c.Category, Amount = c.Amount }).ToList(),
            Months = p.Months.Select(m => new ProfitLossMonthDto
            {
                Month = m.Month, NetSales = m.NetSales, CostOfGoods = m.CostOfGoods, Expenses = m.Expenses, NetProfit = m.NetProfit,
            }).ToList(),
            EstimatedCostLines = p.EstimatedCostLines,
            MissingCostLines = p.MissingCostLines,
        };
    }

    public async Task<byte[]> CsvAsync(DateOnly from, DateOnly to)
    {
        var p = await BuildAsync(from, to);
        var settings = await store.GetStoreSettingsAsync();
        var csv = new StringBuilder();
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(CsvCell.Quote))).Append("\r\n");

        Row("Profit and loss", settings.StoreName);
        Row("Period", Iso(from), Iso(to));
        Row("Currency", p.CurrencyCode);
        Row();
        Row("Sales incl. VAT", Number(p.SalesInclVat));
        Row("Returns incl. VAT", Number(-p.Returns));
        Row("VAT on sales less returns", Number(-p.Vat));
        Row("Net sales", Number(p.NetSales));
        Row("Cost of goods sold", Number(-p.CostOfGoods));
        Row("Gross profit", Number(p.GrossProfit));
        foreach (var c in p.ExpensesByCategory) Row($"Expense: {c.Category}", Number(-c.Amount));
        Row("Total expenses", Number(-p.Expenses));
        Row("Net profit", Number(p.NetProfit));
        Row();
        Row("Month", "Net sales", "Cost of goods", "Expenses", "Net profit");
        foreach (var m in p.Months) Row(m.Month, Number(m.NetSales), Number(m.CostOfGoods), Number(m.Expenses), Number(m.NetProfit));

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", Inv);

    private static string Number(decimal value) => value.ToString("0.##", Inv);
}
