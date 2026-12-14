using System.ComponentModel.DataAnnotations;
using Application.Services.Reports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Api.Reports.Contracts;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Reports;

/// <summary>Sales reports: the period tiles and the sales report of a date range, with CSV and PDF export.</summary>
/// <remarks>
/// Port of the old <c>ReportsController</c>, which needed <c>Reports.View</c> for every action. Its daily / monthly / yearly reports and the
/// top-products / category / trend pop-ups are all this one report with a different range. The old "export" only answered "will be implemented".
/// </remarks>
[Route("api/v1/reports")]
[SwaggerTag("Reports")]
public sealed class ReportsController : ApiControllerBase
{
    /// <summary>Longest range a report is built for; the orders of the range are held in memory.</summary>
    public const int MaxRangeDays = 3660;

    private readonly IReportsApiService _reports;
    private readonly IStringLocalizer<SharedResource> _text;

    public ReportsController(IReportsApiService reports, IStringLocalizer<SharedResource> text)
    {
        _reports = reports;
        _text = text;
    }

    /// <summary>Sales and orders of today, this month and this year, and the month's average order.</summary>
    [HttpGet("summary")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<ReportsSummaryDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getReportsSummary")]
    public async Task<ReportsSummaryDto> Summary() => await _reports.SummaryAsync();

    /// <summary>The sales report for the local days <c>from</c> to <c>to</c> (both inclusive, <c>yyyy-MM-dd</c>). 400 when <c>to</c> is before <c>from</c> or the range is over 3660 days.
    /// Every plan has any range; the CSV and PDF follow the same rules.</summary>
    [HttpGet("sales")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<SalesReportDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getSalesReport")]
    public async Task<ActionResult<SalesReportDto>> Sales([FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to) is { } bad ? bad : await _reports.SalesAsync(from, to);

    /// <summary>The same report as a CSV file.</summary>
    [HttpGet("sales.csv")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("text/csv", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadSalesReportCsv")]
    public async Task<IActionResult> SalesCsv([FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to) is { } bad ? bad : File(await _reports.CsvAsync(from, to), "text/csv", $"sales-report_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");

    /// <summary>The same report as an A4 PDF.</summary>
    [HttpGet("sales.pdf")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadSalesReportPdf")]
    public async Task<IActionResult> SalesPdf([FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
    {
        if (Range(from, to) is { } bad) return bad;
        var (pdf, name) = await _reports.PdfAsync(from, to);
        return File(pdf, "application/pdf", name);
    }

    /// <summary>The VAT return of the local days <c>from</c> to <c>to</c>: VAT collected on sales minus VAT paid on purchases, per currency and in LBP.
    /// Every plan, any period up to 3660 days, like every report.</summary>
    [HttpGet("vat")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<VatReportDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getVatReport")]
    public async Task<ActionResult<VatReportDto>> Vat([FromServices] IVatReportApiService vat, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to) is { } bad ? bad : await vat.ReportAsync(from, to);

    /// <summary>The VAT return as a CSV for the accountant: the totals, then every sale and purchase of the period with its split.</summary>
    [HttpGet("vat.csv")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("text/csv", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadVatReportCsv")]
    public async Task<IActionResult> VatCsv([FromServices] IVatReportApiService vat, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to) is { } bad ? bad : File(await vat.CsvAsync(from, to), "text/csv", $"vat-return_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");

    /// <summary>The declaration's boxes (form Q1-2) as a one-page A4 worksheet in English and Arabic, to copy onto the Ministry's form.</summary>
    [HttpGet("vat/form.pdf")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadVatFormPdf")]
    public async Task<IActionResult> VatFormPdf([FromServices] IVatReportApiService vat, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
    {
        if (Range(from, to) is { } bad) return bad;
        var (pdf, name) = await vat.FormPdfAsync(from, to);
        return File(pdf, "application/pdf", name);
    }

    /// <summary>Turnover over the last four quarters in pounds against the LBP 5 billion at which VAT registration becomes compulsory.</summary>
    [HttpGet("vat/threshold")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<VatThresholdDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getVatThreshold")]
    public async Task<VatThresholdDto> VatThreshold([FromServices] IVatReportApiService vat) => await vat.ThresholdAsync();

    /// <summary>The VAT periods the shop filed, the latest first (reopened ones included). The latest one not reopened locks every day up to its end.</summary>
    [HttpGet("vat/filings")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<IReadOnlyList<VatFilingDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listVatFilings")]
    public async Task<IReadOnlyList<VatFilingDto>> VatFilings([FromServices] IVatReportApiService vat) => await vat.FilingsAsync();

    /// <summary>Marks a period as filed with the Ministry and locks it: a sale in it can no longer be voided (make a return instead), and no
    /// purchase or expense can be added to it or cancelled in it. 400 <c>bad_period</c> / <c>period_not_over</c> (it must end before today);
    /// 409 <c>overlaps_filed</c>.</summary>
    [HttpPost("vat/filings")]
    [RequirePermission(PermissionHelper.Permissions.Reports_Manage)]
    [ProducesResponseType<VatFilingDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "fileVatPeriod")]
    public async Task<ActionResult<VatFilingDto>> FileVat([FromServices] IVatReportApiService vat, VatFilingRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        try
        {
            return await vat.FileAsync(request, CurrentUserId);
        }
        catch (VatFilingRuleException ex)
        {
            return VatRule(ex);
        }
    }

    /// <summary>Reopens the latest filed period (kept, with the reason), unlocking its days. 409 <c>not_latest</c> / <c>already_reopened</c>.</summary>
    [HttpPost("vat/filings/{id:int}/reopen")]
    [RequirePermission(PermissionHelper.Permissions.Reports_Manage)]
    [ProducesResponseType<VatFilingDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "reopenVatPeriod")]
    public async Task<ActionResult<VatFilingDto>> ReopenVat([FromServices] IVatReportApiService vat, int id, VatReopenRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        try
        {
            return await vat.ReopenAsync(id, request.Reason, CurrentUserId) is { } filing ? filing : NotFound();
        }
        catch (VatFilingRuleException ex)
        {
            return VatRule(ex);
        }
    }

    private ObjectResult VatRule(VatFilingRuleException ex)
    {
        var message = _text["VatFiling_" + ex.Code].Value;
        return ex.Code is VatFilingRuleException.BadPeriod or VatFilingRuleException.PeriodNotOver or VatFilingRuleException.ReasonRequired
            ? Failure(StatusCodes.Status400BadRequest, ex.Code, message)
            : ConflictFailure(ex.Code, message);
    }

    /// <summary>Profit and loss of the local days <c>from</c> to <c>to</c> in the main currency: sales less VAT, less cost of goods, less expenses.
    /// Every plan, any period, like every report.</summary>
    [HttpGet("profit-loss")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<ProfitLossDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getProfitLoss")]
    public async Task<ActionResult<ProfitLossDto>> ProfitLoss([FromServices] IProfitLossApiService profitLoss, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to) is { } bad ? bad : await profitLoss.ReportAsync(from, to);

    /// <summary>The profit and loss statement as a CSV.</summary>
    [HttpGet("profit-loss.csv")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("text/csv", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadProfitLossCsv")]
    public async Task<IActionResult> ProfitLossCsv([FromServices] IProfitLossApiService profitLoss, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to) is { } bad ? bad : File(await profitLoss.CsvAsync(from, to), "text/csv", $"profit-loss_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");

    /// <summary>One product over the local days <c>from</c> to <c>to</c>: quantity sold, sales, cost and profit (net of VAT, main currency), the
    /// stock movement, sales per day, and its sale and purchase lines. 404 for an unknown product. Same period rules as the sales report.</summary>
    [HttpGet("product")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<ProductReportDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getProductReport")]
    public async Task<ActionResult<ProductReportDto>> Product([FromServices] IProductReportApiService product, [FromQuery, Required] int productId,
        [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
    {
        if (Range(from, to) is { } bad) return bad;
        return await product.ReportAsync(productId, from, to) is { } report ? report : NotFound();
    }

    /// <summary>The product report as a CSV: summary, stock movement, sale lines, purchase lines.</summary>
    [HttpGet("product.csv")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("text/csv", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadProductReportCsv")]
    public async Task<IActionResult> ProductCsv([FromServices] IProductReportApiService product, [FromQuery, Required] int productId,
        [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
    {
        if (Range(from, to) is { } bad) return bad;
        return await product.CsvAsync(productId, from, to) is { } file ? File(file.Csv, "text/csv", file.FileName) : NotFound();
    }

    private ObjectResult? Range(DateOnly from, DateOnly to)
    {
        if (to < from) return ValidationFailure("to", _text["Rep_RangeBackwards"].Value);
        if (to.DayNumber - from.DayNumber >= MaxRangeDays) return ValidationFailure("to", _text["Rep_RangeTooLong", MaxRangeDays].Value);
        return null;
    }
}
