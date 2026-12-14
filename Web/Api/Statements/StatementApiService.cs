using System.Globalization;
using Application.IServices.Base;
using Application.IServices.Sales;
using Application.IServices.Settings;
using Application.Services.Printing;
using Application.Services.Statements;
using Core.Auditing;
using Core.Entities.Logging;
using Core.Printing;
using Core.Time;
using Microsoft.Extensions.Localization;
using Web.Api.Statements.Contracts;
using static Web.Helpers.CurrencyHelper;

namespace Web.Api.Statements;

/// <summary>Statements of account for customers and suppliers: on screen, as a PDF, and on the receipt printer.</summary>
public interface IStatementApiService
{
    /// <summary>Null when there is no such customer / supplier.</summary>
    Task<StatementDto?> GetAsync(StatementParty party, int id, DateOnly? from, DateOnly to);

    Task<(byte[] Pdf, string FileName)?> PdfAsync(StatementParty party, int id, DateOnly? from, DateOnly to);

    Task<StatementPrintResultDto?> PrintAsync(StatementParty party, int id, DateOnly? from, DateOnly to);
}

public sealed class StatementApiService : IStatementApiService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly IAccountStatementService _statements;
    private readonly ICurrencyService _currencies;
    private readonly IThermalPrinterService _printer;
    private readonly IStoreSettingsService _store;
    private readonly IAuditTrail _audit;
    private readonly IStringLocalizer<SharedResource> _text;

    public StatementApiService(IAccountStatementService statements, ICurrencyService currencies, IThermalPrinterService printer,
        IStoreSettingsService store, IAuditTrail audit, IStringLocalizer<SharedResource> text)
    {
        _statements = statements;
        _currencies = currencies;
        _printer = printer;
        _store = store;
        _audit = audit;
        _text = text;
    }

    public async Task<StatementDto?> GetAsync(StatementParty party, int id, DateOnly? from, DateOnly to)
    {
        if (await LoadAsync(party, id, from, to) is not { } statement) return null;
        var notation = await NotationAsync(statement.CurrencyId);

        return new StatementDto
        {
            PartyId = statement.PartyId,
            Name = statement.Name,
            Phone = statement.Phone,
            Address = statement.Address,
            CurrencyNotation = notation,
            From = statement.From?.ToString("yyyy-MM-dd", Inv),
            To = statement.To.ToString("yyyy-MM-dd", Inv),
            OpeningBalance = statement.Opening,
            Entries = statement.Entries.Select(e => new StatementEntryDto
            {
                Id = e.Id,
                Date = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc),
                Kind = e.Kind,
                Reference = e.Reference,
                Note = e.Note,
                OrderId = e.OrderId,
                Amount = e.Amount,
                Balance = e.Balance,
            }).ToList(),
            Increases = statement.Increases,
            Decreases = statement.Decreases,
            ClosingBalance = statement.Closing,
            BalanceNow = statement.BalanceNow,
        };
    }

    public async Task<(byte[] Pdf, string FileName)?> PdfAsync(StatementParty party, int id, DateOnly? from, DateOnly to)
    {
        if (await LoadAsync(party, id, from, to) is not { } statement) return null;

        var document = await BuildDocumentAsync(party, statement);
        var pdf = _printer.GeneratePdf(document, PdfPaper.A4);
        _audit.LogBusiness(AuditActions.PdfGenerated, $"PDF generated: '{document.Title}'", "PrintJob",
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, paper = nameof(PdfPaper.A4), bytes = pdf.Length, party = party.ToString(), id });
        return (pdf, $"{document.FileName}.pdf");
    }

    public async Task<StatementPrintResultDto?> PrintAsync(StatementParty party, int id, DateOnly? from, DateOnly to)
    {
        if (await LoadAsync(party, id, from, to) is not { } statement) return null;

        var document = await BuildDocumentAsync(party, statement);
        var printed = await _printer.PrintDocumentAsync(document, jobName: document.Title);
        _audit.LogBusiness(
            printed ? AuditActions.Print : AuditActions.PrintFailed,
            printed ? $"Sent '{document.Title}' to the receipt printer" : $"Could not print '{document.Title}' - receipt printer unavailable",
            "PrintJob",
            printed ? AuditOutcome.Success : AuditOutcome.Failure,
            printed ? AuditLogSeverity.Info : AuditLogSeverity.Warning,
            entityLabel: document.Title,
            details: new { document.Title, document.FileName, party = party.ToString(), id });

        return new StatementPrintResultDto { Printed = printed, Message = _text[printed ? "Pos_PrintOk" : "Pos_PrintFailed"].Value };
    }

    private Task<AccountStatement?> LoadAsync(StatementParty party, int id, DateOnly? from, DateOnly to)
        => party == StatementParty.Customer ? _statements.ForCustomerAsync(id, from, to) : _statements.ForSupplierAsync(id, from, to);

    private async Task<string> NotationAsync(int? currencyId)
    {
        var all = await _currencies.GetAllAsync();
        return (all.FirstOrDefault(c => c.Id == currencyId) ?? all.FirstOrDefault(c => c.IsDefault))?.Notation ?? "$";
    }

    private async Task<PrintDocument> BuildDocumentAsync(StatementParty party, AccountStatement s)
    {
        var store = await _store.GetStoreSettingsEntityAsync();
        var notation = await NotationAsync(s.CurrencyId);
        string Money(decimal amount) => FormatCurrency(amount, notation);
        string Signed(decimal amount) => (amount < 0 ? "-" : "+") + Money(Math.Abs(amount));

        var customer = party == StatementParty.Customer;
        var entries = s.Entries
            .Select(e => (
                e.AtUtc.UtcToLocal().ToString("yyyy-MM-dd", Inv),
                Describe(customer, e),
                Signed(e.Amount),
                Money(e.Balance)))
            .ToList();

        var closingLabel = customer
            ? (s.Closing >= 0 ? "BALANCE DUE" : "IN CREDIT")
            : (s.Closing >= 0 ? "WE OWE" : "SUPPLIER OWES US");
        var totals = new List<(string Label, string Value)>
        {
            (customer ? "Charged" : "Bought", Money(s.Increases)),
            ("Paid / taken off", Money(s.Decreases)),
            (closingLabel, Money(Math.Abs(s.Closing))),
        };

        var to = s.To.ToString("yyyy-MM-dd", Inv);
        var period = s.From is { } from ? $"{from.ToString("yyyy-MM-dd", Inv)} to {to}" : $"Up to {to}";
        var balanceNote = s.Closing != s.BalanceNow ? $"Balance today: {Money(s.BalanceNow)}" : null;

        return ReportDocuments.AccountStatement(
            store.StoreName,
            [store.AddressLine1, store.AddressLine2, store.Phone],
            customer ? "Customer" : "Supplier",
            s.Name,
            [("Phone", s.Phone ?? ""), ("Address", s.Address ?? "")],
            period,
            Money(s.Opening),
            entries,
            totals,
            balanceNote,
            $"Statement-{FileSafe(s.Name)}-{to}");
    }

    /// <summary>What the line was, in a few words (the printout is in English, like the other documents).</summary>
    private static string Describe(bool customer, StatementEntry e)
    {
        var what = (customer, e.Kind) switch
        {
            (true, "Sale") => "Sale",
            (true, "SaleReversal") => "Sale cancelled",
            (true, "SaleTransfer") => e.Amount > 0 ? "Sale moved here" : "Sale moved away",
            (true, "SaleReturn") => "Items returned",
            (_, "Purchase") => "Purchase",
            (true, "Payment") => "Payment received",
            (false, "Payment") => "Payment",
            (_, "PaymentCancelled") => "Payment cancelled",
            // A hand correction: since vouchers came in, money paid is a Payment and these are corrections (older ones may be payments
            // typed in by hand; their note says so).
            (_, "ManualAdjustment") => e.Amount < 0 ? "Credit" : "Charge",
            _ => e.Kind,
        };
        var parts = new[] { what, e.Reference, e.Note }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim());
        var text = string.Join(" - ", parts);
        return text.Length > 60 ? text[..57] + "..." : text;
    }

    private static string FileSafe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '-' : c).ToArray()).Trim('-');
        return safe.Length == 0 ? "account" : safe;
    }
}
