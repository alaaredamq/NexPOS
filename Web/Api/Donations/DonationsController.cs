using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Application.IServices.Sales;
using Application.IServices.Settings;
using Application.Services.Printing;
using Application.Services.Products;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Logging;
using Core.Entities.Products;
using Core.Printing;
using Core.Time;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Donations;

public sealed record DonationLineDto
{
    public required int ProductId { get; init; }

    public required string ProductName { get; init; }

    public string? Barcode { get; init; }

    public string? Unit { get; init; }

    public required decimal Quantity { get; init; }

    /// <summary>Cost per unit in the main currency at the time (null when the product had no cost price).</summary>
    public decimal? UnitCost { get; init; }
}

public sealed record DonationDto
{
    public required int Id { get; init; }

    /// <summary><c>DON-000001</c>.</summary>
    public required string Number { get; init; }

    /// <summary><c>goods</c> (products out of stock, see <see cref="Lines"/>) or <c>money</c> (see <see cref="Amount"/>).</summary>
    public required string Kind { get; init; }

    public required DateTime Date { get; init; }

    public string? Recipient { get; init; }

    public string? Notes { get; init; }

    /// <summary>What the goods cost, or the money given, in the main currency.</summary>
    public required decimal TotalCost { get; init; }

    /// <summary>The money given, in its own currency (money donations only).</summary>
    public decimal? Amount { get; init; }

    public int? CurrencyId { get; init; }

    public string? CurrencyCode { get; init; }

    public string? CurrencyNotation { get; init; }

    /// <summary><c>drawer</c>, <c>whish</c>, <c>bank</c> or <c>other</c> (money donations only).</summary>
    public string? PaidFrom { get; init; }

    /// <summary><c>recorded</c> or <c>cancelled</c>.</summary>
    public required string Status { get; init; }

    public string? CancelReason { get; init; }

    public required IReadOnlyList<DonationLineDto> Lines { get; init; }
}

public sealed record DonationLineRequest
{
    [Range(1, int.MaxValue)]
    public required int ProductId { get; init; }

    [Range(0.001, 1_000_000_000)]
    public required decimal Quantity { get; init; }
}

public sealed record DonationRequest
{
    /// <summary><c>goods</c> (default: the <see cref="Lines"/> leave stock) or <c>money</c> (<see cref="Amount"/>, <see cref="CurrencyId"/>,
    /// <see cref="PaidFrom"/>).</summary>
    [RegularExpression("(?i)^(goods|money)$")]
    public string? Kind { get; init; }

    /// <summary>The day it was given (default today).</summary>
    public DateOnly? Day { get; init; }

    [StringLength(150)]
    public string? Recipient { get; init; }

    [StringLength(500)]
    public string? Notes { get; init; }

    /// <summary>The goods (goods donations).</summary>
    public IReadOnlyList<DonationLineRequest>? Lines { get; init; }

    /// <summary>The money given (money donations).</summary>
    [Range(0, 1_000_000_000_000)]
    public decimal? Amount { get; init; }

    public int? CurrencyId { get; init; }

    /// <summary><c>drawer</c> (a cash drop from the user's open drawer), <c>whish</c> (a withdrawal in the Whish wallet), <c>bank</c> or
    /// <c>other</c> (recorded only). Money donations; default <c>other</c>.</summary>
    [RegularExpression("(?i)^(drawer|whish|bank|other)$")]
    public string? PaidFrom { get; init; }
}

public sealed record DonationCurrencyOptionDto
{
    public required int Id { get; init; }

    public required string Code { get; init; }

    public required string Notation { get; init; }
}

/// <summary>What the money form offers.</summary>
public sealed record DonationOptionsDto
{
    /// <summary>The main currency first.</summary>
    public required IReadOnlyList<DonationCurrencyOptionDto> Currencies { get; init; }

    public required int DefaultCurrencyId { get; init; }

    /// <summary>The shop has an active Whish wallet, so money can be given from it.</summary>
    public required bool HasWhishWallet { get; init; }
}

public sealed record DonationCancelRequest
{
    [StringLength(500)]
    public string? Reason { get; init; }
}

public sealed record DonationPrintResultDto
{
    public required bool Printed { get; init; }

    public required string Message { get; init; }
}

/// <summary>
/// Donations: what the shop gives away, goods or money. Goods leave stock with no sale and no money (not in sales, VAT or the drawer) and
/// come back when the donation is cancelled. Money is taken from the drawer (a cash drop) or the Whish wallet, or recorded only; cancelling
/// it keeps that movement (the money did leave). Each has a paper to sign. Refusals: 400 with a code (<c>no_lines</c>,
/// <c>insufficient_stock</c>, <c>bad_amount</c>, <c>drawer_not_open</c>, <c>future_date</c>, <c>already_cancelled</c> ...).
/// </summary>
[Route("api/v1/donations")]
public sealed class DonationsController : ApiControllerBase
{
    private readonly IDonationService _donations;
    private readonly IThermalPrinterService _printer;
    private readonly IStoreSettingsService _store;
    private readonly IAuditTrail _audit;
    private readonly IStringLocalizer<SharedResource> _text;

    public DonationsController(IDonationService donations, IThermalPrinterService printer, IStoreSettingsService store, IAuditTrail audit,
        IStringLocalizer<SharedResource> text)
    {
        _donations = donations;
        _printer = printer;
        _store = store;
        _audit = audit;
        _text = text;
    }

    /// <summary>Donations of the local days <c>from</c> to <c>to</c> (both optional), newest first.</summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [ProducesResponseType<IReadOnlyList<DonationDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listDonations")]
    public async Task<IReadOnlyList<DonationDto>> List([FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
    {
        var fromUtc = from is { } f ? AppTime.LocalDayStartUtc(f.ToDateTime(TimeOnly.MinValue)) : (DateTime?)null;
        var toUtc = to is { } t ? AppTime.LocalDayRangeToUtc(t.ToDateTime(TimeOnly.MinValue), t.ToDateTime(TimeOnly.MinValue)).ToUtc : (DateTime?)null;
        return (await _donations.ListAsync(fromUtc, toUtc)).Select(ToDto).ToList();
    }

    /// <summary>What the money form offers: currencies and whether a Whish wallet is set up.</summary>
    [HttpGet("options")]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [ProducesResponseType<DonationOptionsDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getDonationOptions")]
    public async Task<DonationOptionsDto> Options()
    {
        var o = await _donations.OptionsAsync();
        return new DonationOptionsDto
        {
            Currencies = o.Currencies.Select(c => new DonationCurrencyOptionDto { Id = c.Id, Code = c.Code, Notation = c.Notation }).ToList(),
            DefaultCurrencyId = o.DefaultCurrencyId,
            HasWhishWallet = o.HasWhishWallet,
        };
    }

    [HttpGet("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [ProducesResponseType<DonationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getDonation")]
    public async Task<ActionResult<DonationDto>> Get(int id) => await _donations.GetAsync(id) is { } d ? ToDto(d) : NotFound();

    /// <summary>Gives goods away (they leave stock now) or an amount of money (out of the drawer or Whish now, or recorded only).</summary>
    [HttpPost]
    [RequirePermission(PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType<DonationDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createDonation")]
    public async Task<ActionResult<DonationDto>> Create(DonationRequest request)
    {
        var day = request.Day ?? DateOnly.FromDateTime(DateTime.Now);
        try
        {
            var saved = string.Equals(request.Kind, "money", StringComparison.OrdinalIgnoreCase)
                ? await _donations.CreateMoneyAsync(new NewMoneyDonation(
                    day,
                    request.Recipient,
                    request.Notes,
                    request.Amount ?? 0,
                    request.CurrencyId ?? (await _donations.OptionsAsync()).DefaultCurrencyId,
                    Enum.Parse<ExpensePaidFrom>(request.PaidFrom ?? "other", ignoreCase: true)), CurrentUserId)
                : await _donations.CreateAsync(new NewDonation(
                    day,
                    request.Recipient,
                    request.Notes,
                    (request.Lines ?? []).Select(l => new DonationLineInput(l.ProductId, l.Quantity)).ToList()), CurrentUserId);
            return StatusCode(StatusCodes.Status201Created, ToDto(saved));
        }
        catch (DonationRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    /// <summary>Takes the donation back: its goods return to stock.</summary>
    [HttpPost("{id:int}/cancel")]
    [RequirePermission(PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType<DonationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "cancelDonation")]
    public async Task<ActionResult<DonationDto>> Cancel(int id, DonationCancelRequest request)
    {
        try
        {
            return await _donations.CancelAsync(id, CurrentUserId, request.Reason) is { } d ? ToDto(d) : NotFound();
        }
        catch (DonationRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    /// <summary>The donation paper (items and quantities, lines to sign) on the receipt printer. <c>printed: false</c> when it is not there.</summary>
    [HttpPost("{id:int}/print")]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [ProducesResponseType<DonationPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printDonation")]
    public async Task<ActionResult<DonationPrintResultDto>> Print(int id)
    {
        if (await _donations.GetAsync(id) is not { } d) return NotFound();
        var document = await DocumentAsync(d);
        var printed = await _printer.PrintDocumentAsync(document, jobName: document.Title);
        _audit.LogBusiness(printed ? AuditActions.Print : AuditActions.PrintFailed, $"Donation paper '{document.Title}' {(printed ? "printed" : "not printed")}",
            "PrintJob", printed ? AuditOutcome.Success : AuditOutcome.Failure, printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title, details: new { donationId = id });
        return new DonationPrintResultDto { Printed = printed, Message = _text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value };
    }

    /// <summary>The donation paper as an A4 PDF.</summary>
    [HttpGet("{id:int}/pdf")]
    [RequirePermission(PermissionHelper.Permissions.Products_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getDonationPdf")]
    public async Task<IActionResult> Pdf(int id)
    {
        if (await _donations.GetAsync(id) is not { } d) return NotFound();
        var document = await DocumentAsync(d);
        var pdf = _printer.GeneratePdf(document, PdfPaper.A4);
        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob", entityLabel: document.Title,
            details: new { document.FileName, bytes = pdf.Length, donationId = id });
        return File(pdf, "application/pdf", $"{document.FileName}.pdf");
    }

    private async Task<PrintDocument> DocumentAsync(Donation d)
    {
        var store = await _store.GetStoreSettingsEntityAsync();
        var inv = CultureInfo.InvariantCulture;
        string Quantity(DonationItem i)
            => i.Quantity.ToString("0.###", inv) + (string.IsNullOrWhiteSpace(i.Unit) || i.Unit == "piece" ? "" : $" {i.Unit}");
        var notes = d.Status == DonationStatus.Cancelled ? $"*** CANCELLED *** {d.CancelReason}".Trim() : d.Notes;
        List<(string, string)> lines = d.Kind == DonationKind.Money
            ? [("Cash donation", $"{(d.Amount ?? 0).ToString("#,0.##", inv)} {d.Currency?.Notation ?? d.Currency?.Code}".Trim())]
            : d.Items.OrderBy(i => i.Id).Select(i => (i.ProductName, Quantity(i))).ToList();
        return ReportDocuments.DeliveryNote(
            store.StoreName,
            [store.AddressLine1, store.AddressLine2, store.Phone],
            d.Number,
            d.DonationDate.UtcToLocal().ToString("yyyy-MM-dd", inv),
            [("Given to", d.Recipient ?? "")],
            lines,
            notes,
            title: "DONATION",
            filePrefix: "Donation");
    }

    private static DonationDto ToDto(Donation d) => new()
    {
        Id = d.Id,
        Number = d.Number,
        Kind = d.Kind == DonationKind.Money ? "money" : "goods",
        Date = DateTime.SpecifyKind(d.DonationDate, DateTimeKind.Utc),
        Recipient = d.Recipient,
        Notes = d.Notes,
        TotalCost = d.TotalCost,
        Amount = d.Amount,
        CurrencyId = d.CurrencyId,
        CurrencyCode = d.Currency?.Code,
        CurrencyNotation = d.Currency?.Notation,
        PaidFrom = d.PaidFrom?.ToString().ToLowerInvariant(),
        Status = d.Status == DonationStatus.Cancelled ? "cancelled" : "recorded",
        CancelReason = d.CancelReason,
        Lines = d.Items.OrderBy(i => i.Id).Select(i => new DonationLineDto
        {
            ProductId = i.ProductId, ProductName = i.ProductName, Barcode = i.Barcode, Unit = i.Unit, Quantity = i.Quantity, UnitCost = i.UnitCost,
        }).ToList(),
    };
}
