using System.Globalization;
using Application.IServices.Sales;
using Application.IServices.Settings;
using Application.Services.Printing;
using Application.Services.Sales;
using Core.Auditing;
using Core.Entities.Logging;
using Core.Entities.Sales;
using Core.Printing;
using Core.Time;
using Core.Vat;
using Microsoft.Extensions.Localization;
using Web.Api.CreditNotes.Contracts;
using Web.Api.Infrastructure;
using Web.Api.Orders;
using Web.Api.Receipts.Contracts;

namespace Web.Api.CreditNotes;

public interface ICreditNoteApiService
{
    Task<PagedResult<CreditNoteDto>> ListAsync(PagedQuery query, CreditNoteListQuery filter);

    Task<CreditNoteDto?> GetAsync(int id);

    /// <summary>Null when the receipt does not exist.</summary>
    Task<ReceiptReturnsDto?> ForReceiptAsync(int receiptId, int userId);

    /// <summary>Throws <see cref="CreditNoteRuleException"/> (or <c>FiledPeriodException</c>) on a broken rule.</summary>
    Task<CreditNoteDto> CreateAsync(CreditNoteRequest request, int userId);

    /// <summary>Prints the credit note on the receipt printer; null when it does not exist. <c>printed: false</c> when the printer is unavailable.</summary>
    Task<ReceiptPrintResultDto?> PrintAsync(int id);

    /// <summary>The credit note as an A4 PDF; null when it does not exist.</summary>
    Task<(byte[] Pdf, string FileName)?> GetPdfAsync(int id);
}

/// <summary>Returns against sales (<see cref="ICreditNoteService"/>) for the API.</summary>
public sealed class CreditNoteApiService(
    ICreditNoteService notes,
    ICashDrawerService drawers,
    IWalletService wallets,
    IThermalPrinterService printer,
    IStoreSettingsService store,
    IAuditTrail audit,
    IStringLocalizer<SharedResource> text) : ICreditNoteApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<PagedResult<CreditNoteDto>> ListAsync(PagedQuery query, CreditNoteListQuery filter)
    {
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(filter.From, filter.To);
        var (rows, total) = await notes.SearchAsync(new CreditNoteFilter { FromUtc = fromUtc, ToUtc = toUtc, Search = filter.Search ?? query.Q },
            query.Skip, query.PageSize);
        return PagedResult<CreditNoteDto>.Of(rows.Select(n => ToDto(n, withItems: false)).ToList(), total, query);
    }

    public async Task<CreditNoteDto?> GetAsync(int id) => await notes.GetAsync(id) is { } note ? ToDto(note, withItems: true) : null;

    public async Task<ReceiptReturnsDto?> ForReceiptAsync(int receiptId, int userId)
    {
        if (await notes.ForReceiptAsync(receiptId) is not { } r) return null;

        var voidBlocker = r.IsVoid ? CreditNoteRuleException.ReceiptVoid
            : r.FiledThrough is not null ? Application.Services.Vat.FiledPeriodException.Code
            : r.CreditNotes.Count > 0 ? CreditNoteRuleException.HasReturns
            : null;
        return new ReceiptReturnsDto
        {
            ReceiptId = r.ReceiptId,
            ReceiptNumber = r.ReceiptNumber,
            HasCustomer = r.CustomerId is > 0,
            CurrencyCode = r.CurrencyCode,
            CurrencyNotation = r.CurrencyNotation,
            ReturnBlocker = r.Blocker,
            VoidBlocker = voidBlocker,
            FiledThrough = r.FiledThrough?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DrawerOpen = await drawers.GetOpenSessionIdByUserIdAsync(userId) is not null,
            HasWhishWallet = (await wallets.GetAllAsync()).Any(w => w.Provider == WalletProvider.Whish && w.IsActive),
            Lines = r.Lines.Select(l => new ReturnableLineDto
            {
                ReceiptItemId = l.ReceiptItemId,
                ProductId = l.ProductId,
                ProductName = l.ProductName,
                Unit = l.Unit,
                ByMeasure = l.ByMeasure,
                Sold = l.Sold,
                Returned = l.Returned,
                Left = l.Left,
                Paid = l.Paid,
                AmountLeft = l.AmountLeft,
            }).ToList(),
            CreditNotes = r.CreditNotes.Select(n => ToDto(n, withItems: true, receiptNumber: r.ReceiptNumber)).ToList(),
        };
    }

    public async Task<CreditNoteDto> CreateAsync(CreditNoteRequest request, int userId)
    {
        var created = await notes.CreateAsync(new NewCreditNote(
            request.ReceiptId,
            request.Lines.Select(l => new NewCreditNoteLine(l.ReceiptItemId, l.Quantity, l.Restock)).ToList(),
            Enum.Parse<CreditRefundMethod>(request.RefundMethod, ignoreCase: true),
            request.Reason), userId);
        return ToDto(created, withItems: true);
    }

    public async Task<ReceiptPrintResultDto?> PrintAsync(int id)
    {
        if (await DocumentAsync(id) is not { } document) return null;
        var printed = await printer.PrintDocumentAsync(document, jobName: document.Title);
        audit.LogBusiness(
            printed ? AuditActions.Print : AuditActions.PrintFailed,
            printed ? $"Sent '{document.Title}' to the receipt printer" : $"Could not print '{document.Title}' - receipt printer unavailable",
            "PrintJob",
            printed ? AuditOutcome.Success : AuditOutcome.Failure,
            printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, creditNoteId = id });

        return new ReceiptPrintResultDto
        {
            Printed = printed,
            Message = text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value,
            PdfUrl = $"/api/v1/credit-notes/{id}/pdf",
        };
    }

    public async Task<(byte[] Pdf, string FileName)?> GetPdfAsync(int id)
    {
        if (await DocumentAsync(id) is not { } document) return null;
        var pdf = printer.GeneratePdf(document, PdfPaper.A4);
        audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length, creditNoteId = id });
        return (pdf, $"{document.FileName}.pdf");
    }

    /// <summary>
    /// The paper of a return, as the customer and the accountant need it: the original receipt it reverses, each line given back, the VAT
    /// given back (in LBP as declared), how the money went back, why, and a line for the customer to sign.
    /// </summary>
    private async Task<PrintDocument?> DocumentAsync(int id)
    {
        if (await notes.GetAsync(id) is not { } n) return null;
        var settings = await store.GetStoreSettingsEntityAsync();
        var notation = n.Currency?.Notation ?? "";
        string Money(decimal amount) => $"{notation}{amount.ToString("N2", Inv)}";

        var receipt = n.Receipt;
        var customer = !string.IsNullOrWhiteSpace(receipt?.CustomerName) ? receipt.CustomerName
            : n.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : "";
        var phone = !string.IsNullOrWhiteSpace(receipt?.CustomerPhone) ? receipt.CustomerPhone : n.Customer?.PhoneNumber;

        var items = n.Items.OrderBy(i => i.Id).Select(i =>
        {
            var quantity = i.Quantity.ToString("0.###", Inv);
            var unit = i.ReceiptItem?.Unit;
            if (!string.IsNullOrWhiteSpace(unit) && !unit.Equals("piece", StringComparison.OrdinalIgnoreCase)) quantity += $" {unit}";
            var mark = i.VatTreatment switch
            {
                Core.Enum.VatTreatment.Exempt => "exempt",
                Core.Enum.VatTreatment.ZeroRated => "zero-rated",
                _ => null,
            };
            return new CreditNoteLine(i.ProductName, quantity, Money(i.Amount), n.TaxAmount != 0 || receipt?.TaxIncluded == true ? mark : null);
        }).ToList();

        var totals = new List<(string Label, string Value)>();
        if (n.TaxAmount != 0)
        {
            var rate = n.Items.Where(i => i.TaxRate > 0).Select(i => i.TaxRate).DefaultIfEmpty(settings.VatRatePercent).Max();
            totals.Add(("Excl. VAT", Money(n.Total - n.TaxAmount)));
            totals.Add(($"VAT {rate.ToString("0.##", Inv)}%", Money(n.TaxAmount)));
            if (n.TaxAmountLbp is { } lbp && !string.Equals(n.Currency?.Code, "LBP", StringComparison.OrdinalIgnoreCase))
                totals.Add(("VAT in LBP", $"{lbp.ToString("N0", Inv)} LBP"));
        }
        totals.Add(("TOTAL GIVEN BACK", Money(n.Total)));

        var madeBy = n.User is { } u ? ($"{u.FirstName} {u.LastName}".Trim() is { Length: > 0 } name ? name : u.Username) : "";

        return ReportDocuments.CreditNote(
            settings.StoreName,
            [settings.AddressLine1, settings.AddressLine2, settings.Phone],
            settings.VatRegistered && !string.IsNullOrWhiteSpace(settings.TaxId) ? settings.TaxId : null,
            n.Number,
            n.CreditDate.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv),
            [
                ("Receipt", receipt?.ReceiptNumber ?? ""),
                ("Invoice", receipt?.InvoiceNumber ?? ""),
                ("Sale date", receipt is null ? "" : receipt.ReceiptDate.UtcToLocal().ToString("yyyy-MM-dd", Inv)),
                ("Customer", customer ?? ""),
                ("Phone", phone ?? ""),
            ],
            items,
            totals,
            [.. LbpRows(n), ("Given back by", RefundLabel(n.RefundMethod)), ("Made by", madeBy)],
            n.Reason);
    }

    /// <summary>What a return in dollars gives back in pounds, at its sale's rate; nothing for a return in pounds or from before rates were kept.</summary>
    private static List<(string Label, string Value)> LbpRows(CreditNote n)
    {
        if (n.Currency?.Code is not { } code || code == "LBP" || n.Receipt?.LbpRate is not > 0) return [];
        var rate = n.Receipt.LbpRate.Value;
        return
        [
            ("Total in LBP", $"{Math.Round(n.Total * rate, 0, MidpointRounding.AwayFromZero).ToString("N0", Inv)} LBP"),
            ("Rate", $"1 {code} = {rate.ToString("#,##0.##", Inv)} LBP"),
        ];
    }

    private static string RefundLabel(CreditRefundMethod method) => method switch
    {
        CreditRefundMethod.Cash => "Cash",
        CreditRefundMethod.Account => "Customer account",
        CreditRefundMethod.Whish => "Whish",
        _ => "Card / other",
    };

    private static CreditNoteDto ToDto(CreditNote n, bool withItems, string? receiptNumber = null) => new()
    {
        Id = n.Id,
        Number = n.Number,
        Date = DateTime.SpecifyKind(n.CreditDate, DateTimeKind.Utc),
        ReceiptId = n.ReceiptId,
        ReceiptNumber = receiptNumber ?? n.Receipt?.ReceiptNumber ?? "",
        CustomerId = n.CustomerId,
        CustomerName = n.Customer is { } c && !string.IsNullOrWhiteSpace($"{c.FirstName} {c.LastName}".Trim()) ? $"{c.FirstName} {c.LastName}".Trim() : null,
        CurrencyCode = n.Currency?.Code ?? "",
        CurrencyNotation = n.Currency?.Notation ?? "",
        Total = n.Total,
        TaxAmount = n.TaxAmount,
        TaxAmountLbp = n.TaxAmountLbp,
        RefundMethod = n.RefundMethod.ToString().ToLowerInvariant(),
        Reason = n.Reason,
        UserName = n.User is { } u ? (string.IsNullOrWhiteSpace($"{u.FirstName} {u.LastName}".Trim()) ? u.Username : $"{u.FirstName} {u.LastName}".Trim()) : null,
        Items = withItems
            ? n.Items.OrderBy(i => i.Id).Select(i => new CreditNoteItemDto
            {
                ReceiptItemId = i.ReceiptItemId,
                ProductId = i.ProductId,
                ProductName = i.ProductName,
                Quantity = i.Quantity,
                Amount = i.Amount,
                VatTreatment = VatNames.Name(i.VatTreatment),
                TaxAmount = i.TaxAmount,
                Restocked = i.Restocked,
            }).ToList()
            : [],
    };
}
