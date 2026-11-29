using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Application.Services.Notifications;
using Application.Services.Products;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Api.Reports;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Expiry;

public sealed record ExpiryBatchDto
{
    public required int Id { get; init; }

    public required int ProductId { get; init; }

    public required string ProductName { get; init; }

    public string? Barcode { get; init; }

    public string? Unit { get; init; }

    /// <summary><c>yyyy-MM-dd</c>.</summary>
    public required string ExpiryDate { get; init; }

    /// <summary>Units left with this date.</summary>
    public required decimal Quantity { get; init; }

    public required decimal InitialQuantity { get; init; }

    public int? PurchaseId { get; init; }

    public string? Note { get; init; }

    /// <summary>Days until the date; negative once expired.</summary>
    public required int DaysLeft { get; init; }

    /// <summary><c>expired</c>, <c>soon</c> (within the alert period) or <c>ok</c>.</summary>
    public required string Status { get; init; }
}

public sealed record ExpiryOverviewDto
{
    /// <summary>How many days ahead the shop is alerted.</summary>
    public required int AlertDays { get; init; }

    public required int ExpiredBatches { get; init; }

    public required int SoonBatches { get; init; }

    /// <summary>Earliest date first.</summary>
    public required IReadOnlyList<ExpiryBatchDto> Batches { get; init; }
}

public sealed record ProductExpiryDto
{
    public required int ProductId { get; init; }

    public required decimal Stock { get; init; }

    /// <summary>Units in stock with no expiry date.</summary>
    public required decimal Undated { get; init; }

    public required int AlertDays { get; init; }

    public required IReadOnlyList<ExpiryBatchDto> Batches { get; init; }
}

public sealed record ExpiryBatchRequest
{
    [Required]
    public required DateOnly ExpiryDate { get; init; }

    [Range(0.001, 1_000_000_000)]
    public required decimal Quantity { get; init; }

    [StringLength(200)]
    public string? Note { get; init; }
}

public sealed record ExpiryBatchQuantityRequest
{
    [Range(0, 1_000_000_000)]
    public required decimal Quantity { get; init; }
}

public sealed record ExpirySettingsDto
{
    [Range(0, 365)]
    public required int AlertDays { get; init; }
}

/// <summary>
/// Expiry dates: a product's stock split into batches by the day they expire (20 until one date, 30 until another), the shop-wide list
/// earliest first, and the alert period. Batches are made by purchases and by stock added with a date; here existing units get a date and a
/// batch can be corrected. Every change re-checks the expiry alerts (one per batch).
/// </summary>
[Route("api/v1/expiry")]
public sealed class ExpiryController : ApiControllerBase
{
    private readonly IExpiryBatchService _batches;
    private readonly IExpiryAlertService _alerts;

    public ExpiryController(IExpiryBatchService batches, IExpiryAlertService alerts)
    {
        _batches = batches;
        _alerts = alerts;
    }

    /// <summary>Batches with units left, earliest date first. <c>withinDays</c>: only those expiring by today + that many days (expired
    /// ones included); <c>q</c>: product name or exact barcode.</summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [ProducesResponseType<ExpiryOverviewDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getExpiryOverview")]
    public async Task<ExpiryOverviewDto> Overview([FromQuery, Range(0, 3650)] int? withinDays, [FromQuery] string? q)
    {
        var days = await AlertDaysAsync();
        var rows = (await _batches.ListAsync(withinDays, q)).Select(r => ToDto(r, days)).ToList();
        return new ExpiryOverviewDto
        {
            AlertDays = days,
            ExpiredBatches = rows.Count(r => r.Status == "expired"),
            SoonBatches = rows.Count(r => r.Status == "soon"),
            Batches = rows,
        };
    }

    /// <summary>The same list as a CSV.</summary>
    [HttpGet("export")]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [Produces("text/csv")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/csv")]
    [SwaggerOperation(OperationId = "exportExpiry")]
    public async Task<IActionResult> Export([FromQuery, Range(0, 3650)] int? withinDays, [FromQuery] string? q)
    {
        var days = await AlertDaysAsync();
        var csv = new StringBuilder();
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(CsvCell.Quote))).Append("\r\n");
        Row("Product", "Barcode", "Expiry date", "Days left", "Quantity left", "Received", "Status");
        foreach (var r in (await _batches.ListAsync(withinDays, q)).Select(r => ToDto(r, days)))
            Row(r.ProductName, r.Barcode ?? "", r.ExpiryDate, r.DaysLeft.ToString(CultureInfo.InvariantCulture), Number(r.Quantity), Number(r.InitialQuantity), r.Status);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv", $"expiry_{DateTime.Now:yyyyMMdd}.csv");
    }

    /// <summary>One product's stock by expiry date: its batches and the units with no date.</summary>
    [HttpGet("products/{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [ProducesResponseType<ProductExpiryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getProductExpiry")]
    public async Task<ActionResult<ProductExpiryDto>> Product(int id)
        => await ProductDtoAsync(id) is { } dto ? dto : NotFound();

    /// <summary>Gives an expiry date to units already in stock that have none (stock does not change). 400 <c>not_enough_undated</c> when
    /// fewer units are undated.</summary>
    [HttpPost("products/{id:int}/batches")]
    [RequirePermission(PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType<ProductExpiryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addProductExpiryBatch")]
    public async Task<ActionResult<ProductExpiryDto>> AddBatch(int id, ExpiryBatchRequest request)
    {
        try
        {
            await _batches.AssignAsync(id, request.ExpiryDate, request.Quantity, request.Note);
        }
        catch (ExpiryBatchException ex) when (ex.Code == "product_not_found")
        {
            return NotFound();
        }
        catch (ExpiryBatchException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
        await _alerts.CheckAsync();
        return (await ProductDtoAsync(id))!;
    }

    /// <summary>Corrects how many units are left in a batch (0 empties it); the difference becomes undated stock. Stock does not change.</summary>
    [HttpPut("batches/{batchId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setExpiryBatchQuantity")]
    public async Task<IActionResult> SetBatch(int batchId, ExpiryBatchQuantityRequest request)
    {
        try
        {
            if (!await _batches.SetQuantityAsync(batchId, request.Quantity)) return NotFound();
        }
        catch (ExpiryBatchException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
        await _alerts.CheckAsync();
        return NoContent();
    }

    /// <summary>How many days before a date the shop is alerted (0-365). The alerts are re-checked at once.</summary>
    [HttpPut("settings")]
    [RequirePermission(PermissionHelper.Permissions.Settings_Edit)]
    [ProducesResponseType<ExpirySettingsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setExpirySettings")]
    public async Task<ExpirySettingsDto> Settings(ExpirySettingsDto request)
        => new() { AlertDays = await _alerts.SetAlertDaysAsync(request.AlertDays) };

    private async Task<ProductExpiryDto?> ProductDtoAsync(int id)
    {
        if (await _batches.ForProductAsync(id) is not { } p) return null;
        var days = await AlertDaysAsync();
        return new ProductExpiryDto
        {
            ProductId = p.ProductId, Stock = p.Stock, Undated = p.Undated, AlertDays = days, Batches = p.Batches.Select(b => ToDto(b, days)).ToList(),
        };
    }

    private Task<int> AlertDaysAsync() => _alerts.GetAlertDaysAsync();

    private static ExpiryBatchDto ToDto(ExpiryBatchRow r, int alertDays) => new()
    {
        Id = r.Id,
        ProductId = r.ProductId,
        ProductName = r.ProductName,
        Barcode = r.Barcode,
        Unit = r.Unit,
        ExpiryDate = r.ExpiryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Quantity = r.Quantity,
        InitialQuantity = r.InitialQuantity,
        PurchaseId = r.PurchaseId,
        Note = r.Note,
        DaysLeft = r.DaysLeft,
        Status = r.DaysLeft < 0 ? "expired" : r.DaysLeft <= alertDays ? "soon" : "ok",
    };

    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
