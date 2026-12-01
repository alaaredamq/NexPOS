using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Application.IServices.Sales;
using Application.IServices.Settings;
using Application.IServices.Users;
using Application.Services.Printing;
using Core.Auditing;
using Core.Entities.Logging;
using Core.Printing;
using Microsoft.Extensions.Localization;
using Web.Api.Pos.Contracts;
using static Web.Helpers.CurrencyHelper;

namespace Web.Api.Pos;

/// <summary>A proforma invoice of the cart: the server prices it exactly as checkout would, and nothing is saved or sold.</summary>
public sealed class PosProformaRequest
{
    [Required]
    public PosCartInput Cart { get; set; } = new();

    /// <summary>Null or 0: no customer on the paper.</summary>
    public int? CustomerId { get; set; }

    /// <summary>How long the prices hold, in days (default 7).</summary>
    [Range(1, 365)]
    public int ValidDays { get; set; } = 7;

    [StringLength(500)]
    public string? Notes { get; set; }
}

public sealed record PosProformaPrintResultDto
{
    public required bool Printed { get; init; }

    public required string Message { get; init; }
}

public interface IPosProformaService
{
    Task<PosProformaPrintResultDto> PrintAsync(PosProformaRequest request);

    Task<(byte[] Pdf, string FileName)> PdfAsync(PosProformaRequest request);
}

public sealed class PosProformaService : IPosProformaService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly IPosPricingService _pricing;
    private readonly ICustomerService _customers;
    private readonly IStoreSettingsService _store;
    private readonly IThermalPrinterService _printer;
    private readonly IAuditTrail _audit;
    private readonly IStringLocalizer<SharedResource> _text;

    public PosProformaService(IPosPricingService pricing, ICustomerService customers, IStoreSettingsService store, IThermalPrinterService printer,
        IAuditTrail audit, IStringLocalizer<SharedResource> text)
    {
        _pricing = pricing;
        _customers = customers;
        _store = store;
        _printer = printer;
        _audit = audit;
        _text = text;
    }

    public async Task<PosProformaPrintResultDto> PrintAsync(PosProformaRequest request)
    {
        var document = await BuildAsync(request);
        var printed = await _printer.PrintDocumentAsync(document, jobName: document.Title);
        _audit.LogBusiness(
            printed ? AuditActions.Print : AuditActions.PrintFailed,
            printed ? $"Sent '{document.Title}' to the receipt printer" : $"Could not print '{document.Title}' - receipt printer unavailable",
            "PrintJob",
            printed ? AuditOutcome.Success : AuditOutcome.Failure,
            printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, lines = request.Cart.Lines.Count, request.CustomerId });
        return new PosProformaPrintResultDto { Printed = printed, Message = _text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value };
    }

    public async Task<(byte[] Pdf, string FileName)> PdfAsync(PosProformaRequest request)
    {
        var document = await BuildAsync(request);
        var pdf = _printer.GeneratePdf(document, PdfPaper.A4);
        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length, request.CustomerId });
        return (pdf, $"{document.FileName}.pdf");
    }

    private async Task<PrintDocument> BuildAsync(PosProformaRequest request)
    {
        if (request.Cart.Lines.Count == 0)
            throw PosRuleException.Raw(StatusCodes.Status400BadRequest, "validation_failed", "The cart is empty.", "cart");

        // The same pricing as the till and checkout: same refusals (unknown product, price below cost ...), same numbers.
        var cart = await _pricing.PriceAsync(request.Cart);
        var store = await _store.GetStoreSettingsEntityAsync();
        var notation = cart.CurrencyNotation;
        string Money(decimal amount) => FormatCurrency(amount, notation);

        var customer = request.CustomerId is > 0 ? await TryGetCustomerAsync(request.CustomerId.Value) : null;
        if (request.CustomerId is > 0 && customer is null)
            throw new PosRuleException(StatusCodes.Status409Conflict, PosCodes.CustomerNotFound, "Pos_CustomerNotFound", "customerId");

        var now = DateTime.Now;
        var number = $"PF-{now.ToString("yyyyMMdd-HHmmss", Inv)}";
        var items = cart.Lines.Select(l =>
        {
            var quantity = l.WeightOrVolume is > 0 ? l.WeightOrVolume.Value : l.Quantity;
            var name = string.IsNullOrWhiteSpace(l.PriceLabel) ? l.Name : $"{l.Name} ({l.PriceLabel})";
            return (name, $"{quantity.ToString("0.###", Inv)} x {Money(l.UnitPrice)}", Money(l.LineTotal));
        }).ToList();

        var totals = new List<(string Label, string Value)> { ("Subtotal", Money(cart.Subtotal)) };
        if (cart.DiscountAmount > 0)
        {
            var label = string.IsNullOrWhiteSpace(request.Cart.DiscountLabel) ? "Discount" : request.Cart.DiscountLabel.Trim();
            totals.Add(($"{label} {cart.DiscountPercentage.ToString("0.##", Inv)}%", "-" + Money(cart.DiscountAmount)));
        }
        totals.Add(("TOTAL", Money(cart.Total)));

        var vatNote = store.VatRegistered
            ? $"Prices include VAT {store.VatRatePercent.ToString("0.##", Inv)}%" + (string.IsNullOrWhiteSpace(store.TaxId) ? "" : $" - VAT No. {store.TaxId}")
            : null;

        return ReportDocuments.Proforma(
            store.StoreName,
            [store.AddressLine1, store.AddressLine2, store.Phone],
            number,
            now.ToString("yyyy-MM-dd HH:mm", Inv),
            now.Date.AddDays(request.ValidDays).ToString("yyyy-MM-dd", Inv),
            [
                ("Customer", customer is null ? "" : $"{customer.FirstName} {customer.LastName}".Trim()),
                ("Phone", customer?.PhoneNumber ?? ""),
                ("Address", customer?.Address ?? ""),
            ],
            items,
            totals,
            vatNote,
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim());
    }

    private async Task<Core.Entities.Users.Customer?> TryGetCustomerAsync(int id)
    {
        try { return await _customers.GetByIdAsync(id); }
        catch (Exception) { return null; } // the repository throws for an unknown (or deleted) id
    }
}
