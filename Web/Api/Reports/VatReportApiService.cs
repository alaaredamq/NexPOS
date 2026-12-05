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

    Task<IReadOnlyList<VatFilingDto>> FilingsAsync();

    /// <summary>Throws <see cref="VatFilingRuleException"/> on a broken rule.</summary>
    Task<VatFilingDto> FileAsync(VatFilingRequest request, int userId);

    /// <summary>Null when the filing does not exist; throws <see cref="VatFilingRuleException"/> on a broken rule.</summary>
    Task<VatFilingDto?> ReopenAsync(int id, string reason, int userId);
}

/// <summary>The VAT return (<see cref="IVatReturnService"/>) for the API: local days in, totals and the accountant's CSV out.</summary>
public sealed class VatReportApiService(IVatReturnService vat, IVatFilingService filings, IStoreSettingsService store) : IVatReportApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private async Task<VatReturn> BuildAsync(DateOnly from, DateOnly to)
    {
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(from, to);
        return await vat.BuildAsync(fromUtc!.Value, toUtc!.Value);
    }

    /// <summary>
    /// Box 310: the credit this very period was filed with when it is filed (and not reopened), else what the last filing before it
    /// handed on.
    /// </summary>
    private async Task<(decimal CarriedIn, Core.Entities.Finance.VatFiling? From, bool Filed)> CarriedInAsync(DateOnly from, DateOnly to)
    {
        var all = await filings.ListAsync();
        var day = from.ToDateTime(TimeOnly.MinValue);
        if (all.FirstOrDefault(f => f.ReopenedAt == null && f.PeriodFrom.Date == day && f.PeriodTo.Date == to.ToDateTime(TimeOnly.MinValue)) is { } filed)
            return (filed.CarriedInLbp, all.Where(f => f.ReopenedAt == null && f.PeriodTo < day).OrderByDescending(f => f.PeriodTo).FirstOrDefault(), true);
        var (carriedIn, previous) = await filings.CarriedInAsync(day);
        return (carriedIn, previous, false);
    }

    private static VatFormDto FormDto(VatForm form, (decimal CarriedIn, Core.Entities.Finance.VatFiling? From, bool Filed) carried)
    {
        var result = form.Result(carried.CarriedIn);
        return new VatFormDto
        {
            Box100Amount = form.Box100Amount,
            Box100Vat = form.Box100Vat,
            Box130Amount = form.Box130Amount,
            Box140Amount = form.Box140Amount,
            Box190Amount = form.Box190Amount,
            Box190Vat = form.Box190Vat,
            Box200Amount = form.Box200Amount,
            Box200Vat = form.Box200Vat,
            Box210Amount = form.Box210Amount,
            Box210Vat = form.Box210Vat,
            Box250Amount = form.Box250Amount,
            Box250Vat = form.Box250Vat,
            Box300 = result.Box300,
            Box310 = result.Box310,
            Box330 = result.Box330,
            Box340 = result.Box340,
            Box350 = result.Box350,
            CarriedInFrom = carried.From?.PeriodFrom.ToString("yyyy-MM-dd", Inv),
            CarriedInTo = carried.From?.PeriodTo.ToString("yyyy-MM-dd", Inv),
            Filed = carried.Filed,
            AtTodaysRate = form.AtTodaysRate,
            WithoutLbp = form.WithoutLbp,
        };
    }

    public async Task<VatReportDto> ReportAsync(DateOnly from, DateOnly to)
    {
        var report = await BuildAsync(from, to);
        var settings = await store.GetStoreSettingsAsync();
        var carried = await CarriedInAsync(from, to);
        return new VatReportDto
        {
            From = Iso(from),
            To = Iso(to),
            Registered = settings.VatRegistered,
            VatNumber = string.IsNullOrWhiteSpace(settings.TaxId) ? null : settings.TaxId,
            SalesVatLbp = report.SalesVatLbp,
            ReturnsVatLbp = report.ReturnsVatLbp,
            OutputVatLbp = report.OutputVatLbp,
            InputVatLbp = report.InputVatLbp,
            VatDueLbp = report.VatDueLbp,
            Sales = report.Sales.Select(ToDto).ToList(),
            Returns = report.Returns.Select(ToDto).ToList(),
            Purchases = report.Purchases.Select(ToDto).ToList(),
            Expenses = report.Expenses.Select(ToDto).ToList(),
            SalesMissingLbp = report.SalesMissingLbp,
            PurchasesMissingLbp = report.PurchasesMissingLbp,
            PurchasesWithoutSupplierVatNumber = report.PurchasesWithoutSupplierVatNumber,
            FiledThrough = (await filings.ListAsync()).FirstOrDefault(f => f.ReopenedAt == null) is { } last ? last.PeriodTo.ToString("yyyy-MM-dd", Inv) : null,
            Form = FormDto(report.Form, carried),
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

        // The declaration's boxes, to copy onto the form: column 1 before VAT, column 2 VAT due, column 3 VAT deductible.
        var form = report.Form;
        var result = form.Result((await CarriedInAsync(from, to)).CarriedIn);
        Row("Form box", "Line", "(1) Amount before VAT, LBP", "(2) VAT due, LBP", "(3) VAT deductible, LBP");
        Row("100", "Net taxable revenue", Number(form.Box100Amount), Number(form.Box100Vat), "");
        Row("130", "Net revenue exempt with right of deduction (zero-rated)", Number(form.Box130Amount), "", "");
        Row("140", "Net revenue exempt without right of deduction", Number(form.Box140Amount), "", "");
        Row("190", "Total of 100 to 180", Number(form.Box190Amount), Number(form.Box190Vat), "");
        Row("200", "Net purchases", Number(form.Box200Amount), "", Number(form.Box200Vat));
        Row("210", "Net expenses", Number(form.Box210Amount), "", Number(form.Box210Vat));
        Row("250", "Total of 200 to 240", Number(form.Box250Amount), "", Number(form.Box250Vat));
        Row("300", "VAT due", Number(result.Box300));
        Row("310", "Less: credit carried over from the previous period", Number(result.Box310));
        Row("330", "Less: VAT deductible for this period", Number(result.Box330));
        Row("340", "Net VAT to pay", Number(result.Box340));
        Row("350", "Credit carried over to the next period", Number(result.Box350));
        Row();
        Row("VAT on sales, LBP", Number(report.SalesVatLbp));
        Row("VAT given back on returns, LBP", Number(report.ReturnsVatLbp));
        Row("Output VAT (sales less returns), LBP", Number(report.OutputVatLbp));
        Row("Input VAT (purchases and expenses), LBP", Number(report.InputVatLbp));
        Row("VAT due, LBP", Number(report.VatDueLbp));
        Row();
        Row("Totals", "Currency", "Documents", "Standard excl. VAT", "Zero-rated", "Exempt", "VAT", "Total incl. VAT");
        foreach (var t in report.Sales) Row("Sales", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        foreach (var t in report.Returns) Row("Returns", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        foreach (var t in report.Purchases) Row("Purchases", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        foreach (var t in report.Expenses) Row("Expenses", t.Code, t.Count.ToString(Inv), Number(t.Standard), Number(t.ZeroRated), Number(t.Exempt), Number(t.Vat), Number(t.Total));
        Row();
        Row("Date", "Type", "Number", "Customer / supplier / payee", "Supplier VAT number", "Supplier invoice / bill / returned receipt", "Currency",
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

    public async Task<IReadOnlyList<VatFilingDto>> FilingsAsync()
        => (await filings.ListAsync()).Select(ToDto).ToList();

    public async Task<VatFilingDto> FileAsync(VatFilingRequest request, int userId)
        => ToDto(await filings.FileAsync(request.From.ToDateTime(TimeOnly.MinValue), request.To.ToDateTime(TimeOnly.MinValue), request.Reference, request.CarriedInLbp, userId));

    public async Task<VatFilingDto?> ReopenAsync(int id, string reason, int userId)
        => await filings.ReopenAsync(id, userId, reason) is { } filing ? ToDto(filing) : null;

    private static VatFilingDto ToDto(Core.Entities.Finance.VatFiling f) => new()
    {
        Id = f.Id,
        From = f.PeriodFrom.ToString("yyyy-MM-dd", Inv),
        To = f.PeriodTo.ToString("yyyy-MM-dd", Inv),
        OutputVatLbp = f.OutputVatLbp,
        InputVatLbp = f.InputVatLbp,
        CarriedInLbp = f.CarriedInLbp,
        VatDueLbp = f.VatDueLbp,
        Reference = f.Reference,
        FiledAt = DateTime.SpecifyKind(f.CreatedAt, DateTimeKind.Utc),
        FiledBy = f.User is { } u ? (string.IsNullOrWhiteSpace($"{u.FirstName} {u.LastName}".Trim()) ? u.Username : $"{u.FirstName} {u.LastName}".Trim()) : null,
        ReopenedAt = f.ReopenedAt is { } r ? DateTime.SpecifyKind(r, DateTimeKind.Utc) : null,
        ReopenReason = f.ReopenReason,
    };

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
