using System.ComponentModel.DataAnnotations;
using Application.IServices.Licensing;
using Common.Licensing;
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
    private readonly ILicenseService _license;

    public ReportsController(IReportsApiService reports, IStringLocalizer<SharedResource> text, ILicenseService license)
    {
        _reports = reports;
        _text = text;
        _license = license;
    }

    /// <summary>Sales and orders of today, this month and this year, and the month's average order.</summary>
    [HttpGet("summary")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<ReportsSummaryDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getReportsSummary")]
    public async Task<ReportsSummaryDto> Summary() => await _reports.SummaryAsync();

    /// <summary>The sales report for the local days <c>from</c> to <c>to</c> (both inclusive, <c>yyyy-MM-dd</c>). 400 when <c>to</c> is before <c>from</c> or the range is over 3660 days.
    /// 403 <c>plan_upgrade_required</c> (feature <c>Reports</c>) on the Basic plan for a range over 7 days; the CSV and PDF follow the same rules.</summary>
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
    /// Every plan, any period up to 3660 days: VAT is owed whatever the plan (the owner's choice), so the Basic 7-day limit does not apply.</summary>
    [HttpGet("vat")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<VatReportDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getVatReport")]
    public async Task<ActionResult<VatReportDto>> Vat([FromServices] IVatReportApiService vat, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to, planLimited: false) is { } bad ? bad : await vat.ReportAsync(from, to);

    /// <summary>The VAT return as a CSV for the accountant: the totals, then every sale and purchase of the period with its split.</summary>
    [HttpGet("vat.csv")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("text/csv", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadVatReportCsv")]
    public async Task<IActionResult> VatCsv([FromServices] IVatReportApiService vat, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to, planLimited: false) is { } bad ? bad : File(await vat.CsvAsync(from, to), "text/csv", $"vat-return_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");

    /// <summary>Profit and loss of the local days <c>from</c> to <c>to</c> in the main currency: sales less VAT, less cost of goods, less expenses.
    /// Every plan, any period (the owner's choice), like the VAT return.</summary>
    [HttpGet("profit-loss")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [ProducesResponseType<ProfitLossDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getProfitLoss")]
    public async Task<ActionResult<ProfitLossDto>> ProfitLoss([FromServices] IProfitLossApiService profitLoss, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to, planLimited: false) is { } bad ? bad : await profitLoss.ReportAsync(from, to);

    /// <summary>The profit and loss statement as a CSV.</summary>
    [HttpGet("profit-loss.csv")]
    [RequirePermission(PermissionHelper.Permissions.Reports_View)]
    [Produces("text/csv", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadProfitLossCsv")]
    public async Task<IActionResult> ProfitLossCsv([FromServices] IProfitLossApiService profitLoss, [FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Range(from, to, planLimited: false) is { } bad ? bad : File(await profitLoss.CsvAsync(from, to), "text/csv", $"profit-loss_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");

    /// <summary>One product over the local days <c>from</c> to <c>to</c>: quantity sold, sales, cost and profit (net of VAT, main currency), the
    /// stock movement, sales per day, and its sale and purchase lines. 404 for an unknown product. Same period rules as the sales report
    /// (403 <c>plan_upgrade_required</c> on Basic for more than 7 days).</summary>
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

    private ObjectResult? Range(DateOnly from, DateOnly to, bool planLimited = true)
    {
        if (to < from) return ValidationFailure("to", _text["Rep_RangeBackwards"].Value);
        if (to.DayNumber - from.DayNumber >= MaxRangeDays) return ValidationFailure("to", _text["Rep_RangeTooLong", MaxRangeDays].Value);
        // Basic covers a week: any 7 days, in the past or this week.
        if (planLimited && to.DayNumber - from.DayNumber >= PlanRules.BasicReportDays && !_license.GetState().Includes(ProFeature.Reports))
            return PlanUpgradeRequired(ProFeature.Reports);
        return null;
    }
}
