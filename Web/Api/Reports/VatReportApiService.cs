using System.Globalization;
using System.Text;
using Application.IServices.Settings;
using Application.Services.Reports;
using Core.Time;
using Web.Api.Orders;
using Web.Api.Reports.Contracts;

namespace Web.Api.Reports;

public interface IVatReportApiService
{
    Task<VatReportDto> ReportAsync(DateOnly from, DateOnly to);

    /// <summary>The return as a CSV for the accountant: the totals, then every sale and purchase with its split.</summary>
    Task<byte[]> CsvAsync(DateOnly from, DateOnly to);
}

/// <summary>The VAT return (<see cref="IVatReturnService"/>) for the API: local days in, totals and the accountant's CSV out.</summary>
public sealed class VatReportApiService(IVatReturnService vat, IStoreSettingsService store) : IVatReportApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private async Task<VatReturn> BuildAsync(DateOnly from, DateOnly to)
    {
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(from, to);
        return await vat.BuildAsync(fromUtc!.Value, toUtc!.Value);
    }

    public async Task<VatReportDto> ReportAsync(DateOnly from, DateOnly to)
    {
        var report = await BuildAsync(from, to);
        var settings = await store.GetStoreSettingsAsync();
        return new VatReportDto
        {
            From = Iso(from),
            To = Iso(to),
            Registered = settings.VatRegistered,
            VatNumber = string.IsNullOrWhiteSpace(settings.TaxId) ? null : settings.TaxId,
            OutputVatLbp = report.OutputVatLbp,
            InputVatLbp = report.InputVatLbp,
            VatDueLbp = report.VatDueLbp,
            Sales = report.Sales.Select(ToDto).ToList(),
            Purchases = report.Purchases.Select(ToDto).ToList(),
            Expenses = report.Expenses.Select(ToDto).ToList(),
            SalesMissingLbp = report.SalesMissingLbp,
            PurchasesMissingLbp = report.PurchasesMissingLbp,
            PurchasesWithoutSupplierVatNumber = report.PurchasesWithoutSupplierVatNumber,
        };
    }

    public async Task<byte[]> CsvAsync(DateOnly from, DateOnly to)
    {
        var report = await BuildAsync(from, to);
        var settings = await store.GetStoreSettingsAsync();
        var csv = new StringBuilder();
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(CsvCell.Quote))).Append("\r\n");

        Row("VAT return", settings.StoreName);
        Row("VAT number", settings.TaxId);
        Row("Period", Iso(from), Iso(to));
        Row();
        Row("Output VAT (sales), LBP", Number(report.OutputVatLbp));
        Row("Input VAT (purchases and expenses), LBP", Number(report.InputVatLbp));
        Row("VAT due, LBP", Number(report.VatDueLbp));
        Row();
        Row("Totals", "Currency", "Documents", "Standard excl. VAT", "Zero-rated", "Exempt", "VAT", "Total incl. VAT");
        foreach (var t in report.Sales) Row("Sales", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        foreach (var t in report.Purchases) Row("Purchases", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        foreach (var t in report.Expenses) Row("Expenses", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        Row();
        Row("Date", "Type", "Number", "Customer / supplier / payee", "Supplier VAT number", "Supplier invoice / bill", "Currency",
            "Standard excl. VAT", "Zero-rated", "Exempt", "VAT", "Total incl. VAT", "VAT LBP");
        foreach (var d in report.Documents)
        {
            Row(d.DateUtc.UtcToLocal().ToString("yyyy-MM-dd", Inv), d.Kind.ToString(), d.Number, d.Counterparty ?? "",
                d.CounterpartyVatNumber ?? "", d.Reference ?? "", d.CurrencyCode,
                Number(d.Standard), Number(d.ZeroRated), Number(d.Exempt), Number(d.Vat), Number(d.Total), d.VatLbp is { } l ? Number(l) : "");
        }

        // A BOM so Excel opens the Arabic names as UTF-8.
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    private static VatReportCurrencyDto ToDto(VatCurrencyTotal t) => new()
    {
        CurrencyCode = t.Code,
        CurrencyNotation = t.Notation,
        Count = t.Count,
        Standard = t.Standard,
        ZeroRated = t.ZeroRated,
        Exempt = t.Exempt,
        Vat = t.Vat,
        Total = t.Total,
    };

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", Inv);

    private static string Number(decimal value) => value.ToString("0.##", Inv);
}
