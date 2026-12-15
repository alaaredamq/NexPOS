using System.Globalization;
using Application.IServices.Sales;
using Core.Auditing;
using Core.Entities.Logging;
using Core.Entities.Sales;
using Core.IRepositories.PrinterTransport;
using Core.IRepositories.Sales;
using Core.Printing;
using Core.Time;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Web.Api.Infrastructure;
using Web.Api.Orders;
using Web.Api.Orders.Contracts;
using Web.Api.Pos;
using Web.Api.Receipts.Contracts;

namespace Web.Api.Receipts;

/// <summary>Filters of the receipts list besides the shared paging/search query. Dates are LOCAL calendar days (yyyy-MM-dd).</summary>
public sealed class ReceiptListQuery
{
    /// <summary><c>valid</c> or <c>void</c>; anything else = both.</summary>
    [FromQuery(Name = "status")]
    public string? Status { get; set; }

    [FromQuery(Name = "from")]
    public DateOnly? From { get; set; }

    [FromQuery(Name = "to")]
    public DateOnly? To { get; set; }

    /// <summary>Only receipts made at this extra PC (a name from <c>receipts/pcs</c>), or <c>@main</c> for the main PC; omitted = every PC.</summary>
    [FromQuery(Name = "pc")]
    public string? Pc { get; set; }
}

/// <summary>What the receipts API needs: list, stats, one receipt, void (a full sale reversal), reprint and PDF.</summary>
public interface IReceiptQueryService
{
    Task<PagedResult<ReceiptListItemDto>> ListAsync(PagedQuery query, ReceiptListQuery filter);

    Task<ReceiptStatsDto> StatsAsync(DateOnly? from, DateOnly? to, string? pc = null);

    Task<IReadOnlyList<string>> PcNamesAsync();

    /// <summary>Throws <see cref="PosRuleException"/> 404 <c>receipt_not_found</c>.</summary>
    Task<ReceiptDetailDto> GetAsync(int id);

    /// <summary>Throws <see cref="PosRuleException"/>: 404 <c>receipt_not_found</c>, 409 <c>receipt_already_void</c>.</summary>
    Task<SaleReversalDto> VoidAsync(int id, string reason, int userId);

    /// <summary>Changes the customer of the sale behind the receipt. Throws <see cref="PosRuleException"/>: 404 <c>receipt_not_found</c>, 409 <c>receipt_already_void</c> / <c>order_closed</c> / <c>customer_not_found</c>, 400 <c>debt_requires_customer</c>.</summary>
    Task<SaleCustomerResultDto> ChangeCustomerAsync(int id, int? customerId, int userId);

    Task<ReceiptPrintResultDto> PrintAsync(int id);

    Task<(byte[] Pdf, string FileName)> GetPdfAsync(int id);

    /// <summary>The sale's delivery note (items and quantities, no prices) on the receipt printer.</summary>
    Task<ReceiptPrintResultDto> PrintDeliveryNoteAsync(int id);

    /// <summary>The sale's delivery note as an A4 PDF.</summary>
    Task<(byte[] Pdf, string FileName)> GetDeliveryNotePdfAsync(int id);

    /// <summary>The sale's A4 invoice. 409 <c>receipt_already_void</c> for a voided receipt.</summary>
    Task<(byte[] Pdf, string FileName)> GetInvoicePdfAsync(int id);
}

public sealed class ReceiptQueryService : IReceiptQueryService
{
    public const int StatsDays = 30;

    private readonly IReceiptRepository _receiptRepo;
    private readonly IReceiptService _receipts;
    private readonly ISaleReversalService _reversal;
    private readonly ISaleCustomerService _saleCustomer;
    private readonly IThermalPrinterService _printer;
    private readonly IAuditTrail _audit;
    private readonly IStringLocalizer<SharedResource> _text;
    private readonly Application.IServices.Settings.IStoreSettingsService _store;
    private readonly Application.Services.Sales.ICreditNoteService _creditNotes;
    private readonly IInvoicePdfBuilder _invoices;
    private readonly Application.Services.Sales.IInvoiceNumbers _invoiceNumbers;

    public ReceiptQueryService(
        IReceiptRepository receiptRepo, IReceiptService receipts, ISaleReversalService reversal, ISaleCustomerService saleCustomer,
        IThermalPrinterService printer, IAuditTrail audit, IStringLocalizer<SharedResource> text,
        Application.IServices.Settings.IStoreSettingsService store, Application.Services.Sales.ICreditNoteService creditNotes,
        IInvoicePdfBuilder invoices, Application.Services.Sales.IInvoiceNumbers invoiceNumbers)
    {
        _invoices = invoices;
        _invoiceNumbers = invoiceNumbers;
        _creditNotes = creditNotes;
        _receiptRepo = receiptRepo;
        _receipts = receipts;
        _reversal = reversal;
        _saleCustomer = saleCustomer;
        _printer = printer;
        _audit = audit;
        _text = text;
        _store = store;
    }

    public async Task<PagedResult<ReceiptListItemDto>> ListAsync(PagedQuery query, ReceiptListQuery filter)
    {
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(filter.From, filter.To);
        bool? isVoid = filter.Status?.ToLowerInvariant() switch { "valid" => false, "void" => true, _ => null };
        var rows = await _receiptRepo.GetListRowsAsync(new ReceiptListFilter(fromUtc, toUtc, isVoid, Pc(filter.Pc)));

        // The old search: receipt number, customer name or total; the phone is added because the old "search receipts" box promised it.
        var term = query.Q?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            rows = rows.Where(r =>
                r.ReceiptNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (r.CustomerName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (r.CustomerPhone?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                r.TotalAmount.ToString(CultureInfo.InvariantCulture).Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // No sort asked for = newest first. The void tab sorts by when the receipt was voided.
        var desc = query.Sort is null || query.Descending;
        IEnumerable<ReceiptListRow> sorted = (query.Sort?.ToLowerInvariant()) switch
        {
            "number" => Order(rows, r => r.ReceiptNumber, desc),
            "customer" => Order(rows, r => r.CustomerName ?? "", desc),
            "cashier" => Order(rows, r => r.CashierName, desc),
            "amount" => Order(rows, r => r.TotalAmount, desc),
            "payment" => Order(rows, r => r.PaymentMethod, desc),
            "voidDate" or "voiddate" => Order(rows, r => r.VoidDate ?? r.ReceiptDate, desc),
            _ => Order(rows, r => r.ReceiptDate, desc),
        };

        var ordered = sorted.ToList();
        var rowsOnPage = ordered.Skip(query.Skip).Take(query.PageSize).ToList();
        var locks = await _creditNotes.VoidLocksAsync(rowsOnPage.Where(r => !r.IsVoid).Select(r => r.OrderId).Distinct().ToList());
        var page = rowsOnPage.Select(r => ToItem(r) with { VoidBlocker = r.IsVoid ? null : locks.BlockerFor(r.OrderId, Utc(r.ReceiptDate)) }).ToList();
        return PagedResult<ReceiptListItemDto>.Of(page, ordered.Count, query);
    }

    private static string? Pc(string? pc) => string.IsNullOrWhiteSpace(pc) ? null : pc;

    public async Task<IReadOnlyList<string>> PcNamesAsync() => await _receiptRepo.GetExtraPcNamesAsync();

    public async Task<ReceiptStatsDto> StatsAsync(DateOnly? from, DateOnly? to, string? pc = null)
    {
        // No range = the last 30 days up to today (local), as the old stats call.
        var today = DateOnly.FromDateTime(DateTime.Now);
        var start = from ?? to?.AddDays(-StatsDays) ?? today.AddDays(-StatsDays);
        var end = to ?? today;
        var (fromUtc, toUtc) = SalesDates.ToUtcRange(start, end);

        var rows = await _receiptRepo.GetListRowsAsync(new ReceiptListFilter(fromUtc, toUtc, Pc: Pc(pc)));
        var valid = rows.Where(r => !r.IsVoid).ToList();

        return new ReceiptStatsDto
        {
            From = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            To = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ValidCount = valid.Count,
            VoidCount = rows.Count - valid.Count,
            Currencies = valid
                .GroupBy(r => new { r.CurrencyId, r.CurrencyNotation })
                .Select(g => new ReceiptCurrencyStatsDto
                {
                    CurrencyId = g.Key.CurrencyId,
                    CurrencyNotation = g.Key.CurrencyNotation,
                    TotalSales = g.Sum(r => r.TotalAmount),
                    ReceiptCount = g.Count(),
                    AverageReceipt = g.Average(r => r.TotalAmount),
                    Daily = g
                        .GroupBy(r => r.ReceiptDate.UtcToLocal().Date)
                        .OrderBy(d => d.Key)
                        .Select(d => new ReceiptDaySalesDto { Date = d.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Amount = d.Sum(r => r.TotalAmount) })
                        .ToList(),
                })
                .OrderByDescending(c => c.TotalSales)
                .ToList(),
            PaymentMethods = valid
                .GroupBy(r => r.PaymentMethod)
                .Select(g => new ReceiptPaymentShareDto { PaymentMethod = g.Key, Count = g.Count() })
                .OrderByDescending(p => p.Count)
                .ThenBy(p => p.PaymentMethod, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
        };
    }

    public async Task<ReceiptDetailDto> GetAsync(int id)
    {
        var r = await FindAsync(id);
        var discount = r.GetDiscount();
        var vat = Core.Vat.ReceiptVat.Of(r);
        var vatNumber = vat is null ? null : (await _store.GetStoreSettingsAsync()).TaxId;

        string? Name(Core.Entities.Users.User? user)
        {
            var name = $"{user?.FirstName} {user?.LastName}".Trim();
            return name.Length == 0 ? null : name;
        }

        var customer = r.Customer != null ? $"{r.Customer.FirstName} {r.Customer.LastName}".Trim() : null;

        return new ReceiptDetailDto
        {
            Id = r.Id,
            ReceiptNumber = r.ReceiptNumber,
            InvoiceNumber = r.InvoiceNumber,
            OrderId = r.OrderId,
            ReceiptDate = Utc(r.ReceiptDate),
            CustomerId = r.Customer != null ? r.CustomerId : null,
            CustomerName = !string.IsNullOrEmpty(r.CustomerName) ? r.CustomerName : (string.IsNullOrEmpty(customer) ? null : customer),
            CustomerPhone = string.IsNullOrEmpty(r.CustomerPhone) ? null : r.CustomerPhone,
            CashierName = Name(r.Cashier) ?? "",
            PcName = r.PcName,
            PaymentMethod = r.PaymentMethod?.Name ?? "",
            CurrencyCode = r.Currency?.Code ?? "",
            CurrencyNotation = r.Currency?.Notation ?? "",
            ExchangeRate = r.ExchangeRate,
            SubTotal = r.SubTotal,
            DiscountAmount = r.DiscountAmount,
            DiscountPercentage = discount.Percentage,
            TaxAmount = r.TaxAmount,
            Vat = vat is null ? null : new ReceiptVatDto
            {
                RatePercent = vat.RatePercent,
                Vat = vat.Vat,
                TotalExcludingVat = vat.TotalExcludingVat,
                VatLbp = vat.VatLbp,
                VatNumber = string.IsNullOrWhiteSpace(vatNumber) ? null : vatNumber,
                HasZeroRated = vat.HasZeroRated,
                HasExempt = vat.HasExempt,
            },
            Adjustment = r.GetAdjustment(),
            TotalAmount = r.TotalAmount,
            AmountPaid = r.AmountPaid,
            ChangeAmount = r.ChangeAmount,
            Cash = r.Cash.OrderByDescending(c => c.CurrencyId == r.CurrencyId).ThenBy(c => c.CurrencyId)
                .Select(c => new ReceiptCashDto { CurrencyId = c.CurrencyId, Notation = c.Currency?.Notation ?? "", Received = c.Received, Change = c.ChangeGiven })
                .ToList(),
            IsFullyPaid = r.IsFullyPaid(),
            Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes,
            IsVoid = r.IsVoid,
            VoidDate = r.VoidDate is { } voided ? Utc(voided) : null,
            VoidReason = r.VoidReason,
            VoidedBy = r.IsVoid ? Name(r.VoidedByUser) : null,
            CreatedAt = Utc(r.CreatedAt),
            PrintedBy = r.PrintedBy,
            PrintedAt = r.PrintedAt is { } printed ? Utc(printed) : null,
            Lines = (r.ReceiptItems ?? []).Where(i => !i.IsDeleted)
                .Select(i => new ReceiptLineDto
                {
                    ProductName = i.ProductName,
                    Barcode = string.IsNullOrEmpty(i.ProductBarcode) ? null : i.ProductBarcode,
                    Quantity = i.Quantity,
                    Unit = string.IsNullOrEmpty(i.Unit) ? null : i.Unit,
                    UnitPrice = i.UnitPrice,
                    DiscountAmount = i.DiscountAmount,
                    TaxAmount = i.TaxAmount,
                    VatMark = r.TaxIncluded ? Core.Vat.ReceiptVat.Mark(i.VatTreatment) : null,
                    LineTotal = i.LineTotal,
                })
                .ToList(),
            Payments = (r.ReceiptPayments ?? []).Where(p => !p.IsDeleted)
                .Select(p => new ReceiptPaymentDto
                {
                    PaymentMethod = p.PaymentMethod?.Name ?? "",
                    ReferenceNumber = string.IsNullOrEmpty(p.ReferenceNumber) ? null : p.ReferenceNumber,
                    Amount = p.Amount,
                    PaymentDate = Utc(p.PaymentDate),
                })
                .ToList(),
        };
    }

    public async Task<SaleReversalDto> VoidAsync(int id, string reason, int userId)
    {
        await FindAsync(id); // a clean 404 before the reversal's own exceptions
        try
        {
            // Voids the receipt AND reverses the sale behind it (order cancelled, stock back, debt/drawer adjusted).
            var result = await _reversal.VoidReceiptAsync(id, userId, reason);
            return new SaleReversalDto
            {
                OrderCancelled = result.OrderCancelled,
                ReceiptsVoided = result.ReceiptsVoided,
                StockLinesRestored = result.StockLinesRestored,
                DebtReversed = result.DebtReversed,
            };
        }
        catch (InvalidOperationException)
        {
            // The service refuses only a receipt that is already void.
            var receipt = await FindAsync(id);
            throw new PosRuleException(StatusCodes.Status409Conflict, SalesCodes.ReceiptAlreadyVoid, "Sales_ReceiptAlreadyVoid", null, receipt.ReceiptNumber);
        }
    }

    public async Task<SaleCustomerResultDto> ChangeCustomerAsync(int id, int? customerId, int userId)
    {
        var receipt = await FindAsync(id);
        if (receipt.IsVoid)
            throw new PosRuleException(StatusCodes.Status409Conflict, SalesCodes.ReceiptAlreadyVoid, "Sales_ReceiptAlreadyVoid", null, receipt.ReceiptNumber);

        return await SaleCustomer.ChangeAsync(_saleCustomer, receipt.OrderId, customerId, userId, () => Task.FromResult(receipt.ReceiptNumber));
    }

    public async Task<ReceiptPrintResultDto> PrintAsync(int id)
    {
        var receipt = await FindAsync(id);
        var document = await _printer.GetReceiptDocumentAsync(receipt);

        // A reprint: straight to the receipt printer, never a new receipt row. A printer problem is an answer, not an error.
        var printed = await _printer.PrintDocumentAsync(document, jobName: document.Title);
        _audit.LogBusiness(
            printed ? AuditActions.Print : AuditActions.PrintFailed,
            printed ? $"Sent '{document.Title}' to the receipt printer" : $"Could not print '{document.Title}' - receipt printer unavailable",
            "PrintJob",
            printed ? AuditOutcome.Success : AuditOutcome.Failure,
            printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, receiptId = id });

        return new ReceiptPrintResultDto
        {
            Printed = printed,
            Message = _text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value,
            PdfUrl = $"/api/v1/receipts/{id}/pdf",
        };
    }

    public async Task<(byte[] Pdf, string FileName)> GetPdfAsync(int id)
    {
        var receipt = await FindAsync(id);
        var document = await _printer.GetReceiptDocumentAsync(receipt);
        var pdf = _printer.GeneratePdf(document, PdfPaper.Receipt);

        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.Receipt), bytes = pdf.Length });
        return (pdf, $"{document.FileName}.pdf");
    }

    public async Task<ReceiptPrintResultDto> PrintDeliveryNoteAsync(int id)
    {
        var document = await DeliveryNoteAsync(await FindAsync(id));
        var printed = await _printer.PrintDocumentAsync(document, jobName: document.Title);
        _audit.LogBusiness(
            printed ? AuditActions.Print : AuditActions.PrintFailed,
            printed ? $"Sent '{document.Title}' to the receipt printer" : $"Could not print '{document.Title}' - receipt printer unavailable",
            "PrintJob",
            printed ? AuditOutcome.Success : AuditOutcome.Failure,
            printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, receiptId = id });

        return new ReceiptPrintResultDto
        {
            Printed = printed,
            Message = _text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value,
            PdfUrl = $"/api/v1/receipts/{id}/delivery-note/pdf",
        };
    }

    public async Task<(byte[] Pdf, string FileName)> GetDeliveryNotePdfAsync(int id)
    {
        var document = await DeliveryNoteAsync(await FindAsync(id));
        var pdf = _printer.GeneratePdf(document, PdfPaper.A4);
        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length, receiptId = id });
        return (pdf, $"{document.FileName}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> GetInvoicePdfAsync(int id)
    {
        var receipt = await FindAsync(id);
        if (receipt.IsVoid)
            throw new PosRuleException(StatusCodes.Status409Conflict, SalesCodes.ReceiptAlreadyVoid, "Sales_ReceiptAlreadyVoid", null, receipt.ReceiptNumber);

        // The first invoice of a sale takes the next number of its year's series; later copies carry the same number.
        var issued = receipt.InvoiceNumber is null;
        receipt.InvoiceNumber = await _invoiceNumbers.IssueAsync(id);
        if (issued)
            _audit.LogBusiness(AuditActions.InvoiceIssued, $"Invoice {receipt.InvoiceNumber} issued for receipt {receipt.ReceiptNumber}", nameof(Receipt),
                entityId: id, entityLabel: receipt.InvoiceNumber, details: new { receipt.InvoiceNumber, receipt.ReceiptNumber });

        var invoice = InvoiceSheet.Of(receipt, await _store.GetStoreSettingsEntityAsync(), Application.Services.Sales.POSCheckoutService.DebtPaymentMethodName);
        var pdf = _invoices.Build(invoice);
        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{invoice.FileName}'", "PrintJob",
            entityLabel: invoice.FileName,
            details: new { invoice.Title, invoice.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length, receiptId = id });
        return (pdf, $"{invoice.FileName}.pdf");
    }

    /// <summary>The delivery note of a sale: who it goes to, and every line with its quantity - no prices.</summary>
    private async Task<PrintDocument> DeliveryNoteAsync(Receipt r)
    {
        var store = await _store.GetStoreSettingsEntityAsync();
        var inv = CultureInfo.InvariantCulture;
        var customer = r.Customer;
        var name = !string.IsNullOrWhiteSpace(r.CustomerName)
            ? r.CustomerName
            : customer is null ? null : $"{customer.FirstName} {customer.LastName}".Trim();
        var phone = !string.IsNullOrWhiteSpace(r.CustomerPhone) ? r.CustomerPhone : customer?.PhoneNumber;
        var address = customer is null
            ? null
            : string.Join(", ", new[] { customer.Address, customer.City }.Where(s => !string.IsNullOrWhiteSpace(s)));

        static string Quantity(decimal quantity, string? unit)
        {
            var number = quantity.ToString("0.###", CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(unit) || unit.Equals("piece", StringComparison.OrdinalIgnoreCase) ? number : $"{number} {unit}";
        }

        return Application.Services.Printing.ReportDocuments.DeliveryNote(
            store.StoreName,
            [store.AddressLine1, store.AddressLine2, store.Phone],
            r.ReceiptNumber ?? r.Id.ToString(inv),
            r.ReceiptDate.UtcToLocal().ToString("yyyy-MM-dd HH:mm", inv),
            [("Customer", name ?? ""), ("Phone", phone ?? ""), ("Address", address ?? "")],
            (r.ReceiptItems ?? []).Where(i => !i.IsDeleted).Select(i => (i.ProductName, Quantity(i.Quantity, i.Unit))).ToList(),
            r.Notes);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private async Task<Receipt> FindAsync(int id)
    {
        try { return await _receipts.GetReceiptAsync(id); }
        catch (ArgumentNullException) { throw new PosRuleException(StatusCodes.Status404NotFound, SalesCodes.ReceiptNotFound, "Sales_ReceiptNotFound"); }
    }

    private static IEnumerable<ReceiptListRow> Order<TKey>(IEnumerable<ReceiptListRow> rows, Func<ReceiptListRow, TKey> key, bool descending)
        => (descending ? rows.OrderByDescending(key) : rows.OrderBy(key)).ThenByDescending(r => r.Id);

    private static ReceiptListItemDto ToItem(ReceiptListRow r) => new()
    {
        Id = r.Id,
        ReceiptNumber = r.ReceiptNumber,
        OrderId = r.OrderId,
        ReceiptDate = Utc(r.ReceiptDate),
        CustomerName = r.CustomerName,
        CashierName = r.CashierName,
        PcName = r.PcName,
        PaymentMethod = r.PaymentMethod,
        TotalAmount = r.TotalAmount,
        CurrencyNotation = r.CurrencyNotation,
        IsVoid = r.IsVoid,
        VoidDate = r.VoidDate is { } voided ? Utc(voided) : null,
        VoidReason = r.VoidReason,
        VoidedBy = r.VoidedBy,
    };

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
