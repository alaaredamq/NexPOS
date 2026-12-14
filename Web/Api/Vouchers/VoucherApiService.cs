using System.Globalization;
using Application.IServices.Finance;
using Application.IServices.Sales;
using Application.IServices.Settings;
using Application.Services.Printing;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Logging;
using Core.Printing;
using Core.Time;
using Microsoft.Extensions.Localization;
using Web.Api.Infrastructure;
using Web.Api.Receipts.Contracts;
using Web.Api.Vouchers.Contracts;

namespace Web.Api.Vouchers;

/// <summary>Which account a voucher call is about: the customer's or the supplier's own vouchers only.</summary>
public readonly record struct VoucherAccount(VoucherKind Kind, int Id)
{
    public static VoucherAccount Customer(int id) => new(VoucherKind.Receipt, id);
    public static VoucherAccount Supplier(int id) => new(VoucherKind.Payment, id);
    public string Path => Kind == VoucherKind.Receipt ? $"/api/v1/customers/{Id}/payments" : $"/api/v1/suppliers/{Id}/payments";
}

public interface IVoucherApiService
{
    /// <summary>Records the voucher (a customer's payment, or a payment to a supplier). Rule failures throw <see cref="VoucherRuleException"/>.</summary>
    Task<VoucherSavedDto> SaveAsync(VoucherAccount account, VoucherRequest request, int userId);

    Task<PagedResult<VoucherDto>> ListAsync(VoucherAccount account, PagedQuery query);

    Task<VoucherDto?> GetAsync(VoucherAccount account, int voucherId);

    Task<VoucherSavedDto?> CancelAsync(VoucherAccount account, int voucherId, string reason, int userId);

    Task<ReceiptPrintResultDto?> PrintAsync(VoucherAccount account, int voucherId);

    Task<(byte[] Pdf, string FileName)?> GetPdfAsync(VoucherAccount account, int voucherId);
}

public sealed class VoucherApiService(
    IVoucherService vouchers,
    IThermalPrinterService printer,
    IStoreSettingsService store,
    IAuditTrail audit,
    IStringLocalizer<SharedResource> text) : IVoucherApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static bool TryParseMethod(string? value, out VoucherMethod method)
    {
        method = VoucherMethod.Other;
        switch (value?.Trim().ToLowerInvariant())
        {
            case "cash": method = VoucherMethod.Cash; return true;
            case "whish": method = VoucherMethod.Whish; return true;
            case "card": method = VoucherMethod.Card; return true;
            case "bank": method = VoucherMethod.Bank; return true;
            case "cheque": method = VoucherMethod.Cheque; return true;
            case "other": method = VoucherMethod.Other; return true;
            default: return false;
        }
    }

    public async Task<VoucherSavedDto> SaveAsync(VoucherAccount account, VoucherRequest request, int userId)
    {
        if (!TryParseMethod(request.Method, out var method))
            throw new ArgumentException("Pick how the money was paid.", nameof(request.Method));

        var input = new NewVoucher(request.Amount, request.CurrencyId, method, request.Reference, request.Notes);
        var saved = account.Kind == VoucherKind.Receipt
            ? await vouchers.CollectAsync(account.Id, input, userId)
            : await vouchers.PaySupplierAsync(account.Id, input, userId);
        return new VoucherSavedDto { Voucher = await ToDtoAsync(saved), Balance = await BalanceAsync(account) };
    }

    public async Task<PagedResult<VoucherDto>> ListAsync(VoucherAccount account, PagedQuery query)
    {
        var filter = account.Kind == VoucherKind.Receipt
            ? new VoucherFilter { Kind = VoucherKind.Receipt, CustomerId = account.Id, Search = query.Q }
            : new VoucherFilter { Kind = VoucherKind.Payment, SupplierId = account.Id, Search = query.Q };
        var (rows, total) = await vouchers.SearchAsync(filter, query.Skip, query.PageSize);
        var items = new List<VoucherDto>();
        foreach (var row in rows) items.Add(await ToDtoAsync(row));
        return PagedResult<VoucherDto>.Of(items, total, query);
    }

    public async Task<VoucherDto?> GetAsync(VoucherAccount account, int voucherId)
        => await FindAsync(account, voucherId) is { } voucher ? await ToDtoAsync(voucher) : null;

    public async Task<VoucherSavedDto?> CancelAsync(VoucherAccount account, int voucherId, string reason, int userId)
    {
        if (await FindAsync(account, voucherId) is null) return null;
        var cancelled = await vouchers.CancelAsync(voucherId, userId, reason);
        return cancelled is null ? null : new VoucherSavedDto { Voucher = await ToDtoAsync(cancelled), Balance = await BalanceAsync(account) };
    }

    public async Task<ReceiptPrintResultDto?> PrintAsync(VoucherAccount account, int voucherId)
    {
        if (await FindAsync(account, voucherId) is not { } voucher) return null;
        var document = await DocumentAsync(voucher);
        var printed = await printer.PrintDocumentAsync(document, jobName: document.Title);
        audit.LogBusiness(
            printed ? AuditActions.Print : AuditActions.PrintFailed,
            printed ? $"Sent '{document.Title}' to the receipt printer" : $"Could not print '{document.Title}' - receipt printer unavailable",
            "PrintJob",
            printed ? AuditOutcome.Success : AuditOutcome.Failure,
            printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, voucherId });
        return new ReceiptPrintResultDto
        {
            Printed = printed,
            Message = text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value,
            PdfUrl = $"{account.Path}/{voucherId}/pdf",
        };
    }

    public async Task<(byte[] Pdf, string FileName)?> GetPdfAsync(VoucherAccount account, int voucherId)
    {
        if (await FindAsync(account, voucherId) is not { } voucher) return null;
        var document = await DocumentAsync(voucher);
        var pdf = printer.GeneratePdf(document, PdfPaper.A4);
        audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length, voucherId });
        return (pdf, $"{document.FileName}.pdf");
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    private async Task<MoneyVoucher?> FindAsync(VoucherAccount account, int voucherId)
    {
        var voucher = await vouchers.GetAsync(voucherId);
        if (voucher is null || voucher.Kind != account.Kind) return null;
        return (account.Kind == VoucherKind.Receipt ? voucher.CustomerId : voucher.SupplierId) == account.Id ? voucher : null;
    }

    private Task<decimal> BalanceAsync(VoucherAccount account) => vouchers.AccountBalanceAsync(account.Kind, account.Id);

    private async Task<(string Code, string Notation)> AccountCurrencyAsync(MoneyVoucher v)
        => await vouchers.AccountCurrencyAsync(v) is { } c ? (c.Code, c.Notation) : ("", "");

    private static string AccountName(MoneyVoucher v) => v.Kind == VoucherKind.Receipt
        ? (v.Customer is { } c ? $"{c.FirstName} {c.LastName}".Trim() : "")
        : v.Supplier?.Name ?? "";

    private static string MethodCode(VoucherMethod method) => method.ToString().ToLowerInvariant();

    private static string MadeBy(MoneyVoucher v) => v.User is { } u
        ? ($"{u.FirstName} {u.LastName}".Trim() is { Length: > 0 } name ? name : u.Username)
        : "";

    private async Task<VoucherDto> ToDtoAsync(MoneyVoucher v)
    {
        var withUser = v.User is null || (v.Kind == VoucherKind.Receipt ? v.Customer is null : v.Supplier is null) ? await vouchers.GetAsync(v.Id) ?? v : v;
        return new VoucherDto
        {
            Id = withUser.Id,
            Number = withUser.Number,
            Kind = withUser.Kind == VoucherKind.Receipt ? "receipt" : "payment",
            Date = DateTime.SpecifyKind(withUser.VoucherDate, DateTimeKind.Utc),
            CustomerId = withUser.CustomerId,
            SupplierId = withUser.SupplierId,
            AccountName = AccountName(withUser),
            Amount = withUser.Amount,
            CurrencyId = withUser.CurrencyId,
            CurrencyCode = withUser.Currency?.Code ?? "",
            CurrencyNotation = withUser.Currency?.Notation ?? "",
            AccountAmount = withUser.AccountAmount,
            AccountNotation = (await AccountCurrencyAsync(withUser)).Notation,
            Method = MethodCode(withUser.Method),
            Reference = withUser.Reference,
            Notes = withUser.Notes,
            MadeBy = MadeBy(withUser),
            IsCancelled = withUser.IsCancelled,
            CancelledAt = withUser.CancelledAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null,
            CancelReason = withUser.CancelReason,
        };
    }

    /// <summary>
    /// The paper: who paid or was paid, the money handed over, what it counted for on the account when the currencies differ (with the
    /// rate), how it was paid, and lines to sign. Same for receipt paper and A4.
    /// </summary>
    private async Task<PrintDocument> DocumentAsync(MoneyVoucher v)
    {
        var settings = await store.GetStoreSettingsEntityAsync();
        string Money(decimal amount, string notation, string code) => code == "LBP"
            ? $"{amount.ToString("#,##0", Inv)} LBP"
            : $"{notation}{amount.ToString("N2", Inv)}";

        var currencyCode = v.Currency?.Code ?? "";
        var (accountCode, accountNotation) = await AccountCurrencyAsync(v);
        var receipt = v.Kind == VoucherKind.Receipt;
        var phone = receipt ? v.Customer?.PhoneNumber : v.Supplier?.Phone;

        var details = new List<(string Label, string Value)>();
        if (!string.Equals(currencyCode, accountCode, StringComparison.OrdinalIgnoreCase) && v.Amount != 0)
        {
            details.Add(("Counted as", Money(v.AccountAmount, accountNotation, accountCode)));
            var rate = v.AccountAmount == 0 ? 0 : v.Amount / v.AccountAmount;
            details.Add(("Rate", rate >= 1
                ? $"1 {accountCode} = {rate.ToString("#,##0.##", Inv)} {currencyCode}"
                : $"1 {currencyCode} = {(1 / rate).ToString("#,##0.####", Inv)} {accountCode}"));
        }
        // Money in dollars is stated in pounds too, at the rate of its day, as on the shop's invoices.
        if (currencyCode != "LBP" && accountCode != "LBP" && v.LbpRate is > 0 and { } lbpRate)
        {
            details.Add(("In LBP", Money(Math.Round(v.Amount * lbpRate, 0, MidpointRounding.AwayFromZero), "", "LBP")));
            details.Add(("Rate", $"1 {currencyCode} = {lbpRate.ToString("#,##0.##", Inv)} LBP"));
        }
        details.Add(("Paid by", MethodLabel(v.Method)));
        details.Add(("Reference", v.Reference ?? ""));
        details.Add(("Note", v.Notes ?? ""));
        details.Add(("Recorded by", MadeBy(v)));

        return ReportDocuments.Voucher(
            settings.StoreName,
            [settings.AddressLine1, settings.AddressLine2, settings.Phone],
            settings.VatRegistered && !string.IsNullOrWhiteSpace(settings.TaxId) ? settings.TaxId : null,
            receipt ? "RECEIPT VOUCHER" : "PAYMENT VOUCHER",
            v.Number,
            v.VoucherDate.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv),
            [(receipt ? "Received from" : "Paid to", AccountName(v)), ("Phone", phone ?? "")],
            (receipt ? "AMOUNT RECEIVED" : "AMOUNT PAID", Money(v.Amount, v.Currency?.Notation ?? "", currencyCode)),
            details,
            v.IsCancelled ? $"{v.CancelledAt?.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv)}: {v.CancelReason}" : null,
            receipt ? ["Received by", "Customer"] : ["Paid by", "Received by (supplier)"]);
    }

    private static string MethodLabel(VoucherMethod method) => method switch
    {
        VoucherMethod.Cash => "Cash",
        VoucherMethod.Whish => "Whish",
        VoucherMethod.Card => "Card",
        VoucherMethod.Bank => "Bank transfer",
        VoucherMethod.Cheque => "Cheque",
        _ => "Other",
    };
}
