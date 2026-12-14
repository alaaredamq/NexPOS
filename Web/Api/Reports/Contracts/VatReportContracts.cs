namespace Web.Api.Reports.Contracts;

/// <summary>
/// The VAT return of a period: VAT collected on sales minus VAT paid on purchases. Amounts are per currency as the documents were made;
/// the LBP figures add up what each document saved at its own day's rate.
/// </summary>
public sealed record VatReportDto
{
    /// <summary><c>yyyy-MM-dd</c>, local days, both inclusive.</summary>
    public required string From { get; init; }

    public required string To { get; init; }

    /// <summary>Whether the shop is VAT-registered now (an unregistered shop's report is empty unless it was registered before).</summary>
    public required bool Registered { get; init; }

    /// <summary>The shop's VAT number now.</summary>
    public string? VatNumber { get; init; }

    /// <summary>VAT collected on the period's sales.</summary>
    public required decimal SalesVatLbp { get; init; }

    /// <summary>VAT given back on the period's returns (credit notes), negative.</summary>
    public required decimal ReturnsVatLbp { get; init; }

    /// <summary>Sales VAT plus (negative) returns VAT: what the shop collected for the state.</summary>
    public required decimal OutputVatLbp { get; init; }

    public required decimal InputVatLbp { get; init; }

    /// <summary>Output minus input: to pay for the period, or (negative) to carry forward.</summary>
    public required decimal VatDueLbp { get; init; }

    public required IReadOnlyList<VatReportCurrencyDto> Sales { get; init; }

    /// <summary>Returns made in the period (dated the day of the return), negative figures.</summary>
    public required IReadOnlyList<VatReportCurrencyDto> Returns { get; init; }

    public required IReadOnlyList<VatReportCurrencyDto> Purchases { get; init; }

    /// <summary>Expenses whose bill carried VAT (input VAT too).</summary>
    public required IReadOnlyList<VatReportCurrencyDto> Expenses { get; init; }

    /// <summary>Sales with VAT saved without an LBP figure (no LBP currency then): not in <see cref="OutputVatLbp"/>.</summary>
    public required int SalesMissingLbp { get; init; }

    public required int PurchasesMissingLbp { get; init; }

    /// <summary>Purchases and expenses with VAT but no VAT number of the supplier or payee: their VAT may not be reclaimable.</summary>
    public required int PurchasesWithoutSupplierVatNumber { get; init; }

    /// <summary>The last day of the latest filed period (<c>yyyy-MM-dd</c>): nothing on or before it can change any more. Null when nothing is filed.</summary>
    public string? FiledThrough { get; init; }

    /// <summary>The figures box by box as the Ministry's periodic declaration (form ق1-2) asks for them, whole LBP.</summary>
    public required VatFormDto Form { get; init; }
}

/// <summary>
/// Part one of the Ministry's periodic VAT declaration (form ق1-2), whole Lebanese pounds. <c>Amount</c> is column 1 (before VAT),
/// <c>Vat</c> column 2 (due) on sales boxes and column 3 (deductible) on purchase boxes. Boxes the app has nothing for are left out.
/// </summary>
public sealed record VatFormDto
{
    /// <summary>Net taxable revenue: standard-rated sales less returns, and its VAT.</summary>
    public required decimal Box100Amount { get; init; }
    public required decimal Box100Vat { get; init; }

    /// <summary>Net revenue exempt with the right to deduct (zero-rated: exports and the like).</summary>
    public required decimal Box130Amount { get; init; }

    /// <summary>Net revenue exempt without the right to deduct.</summary>
    public required decimal Box140Amount { get; init; }

    /// <summary>Total of 100 to 180.</summary>
    public required decimal Box190Amount { get; init; }
    public required decimal Box190Vat { get; init; }

    /// <summary>Net purchases, taxable or not, and their deductible VAT.</summary>
    public required decimal Box200Amount { get; init; }
    public required decimal Box200Vat { get; init; }

    /// <summary>Net expenses, taxable or not, and their deductible VAT.</summary>
    public required decimal Box210Amount { get; init; }
    public required decimal Box210Vat { get; init; }

    /// <summary>Total of 200 to 240.</summary>
    public required decimal Box250Amount { get; init; }
    public required decimal Box250Vat { get; init; }

    /// <summary>VAT due (190, column 2).</summary>
    public required decimal Box300 { get; init; }

    /// <summary>Less: credit carried over from the previous period.</summary>
    public required decimal Box310 { get; init; }

    /// <summary>Less: VAT deductible for this period (250, column 3).</summary>
    public required decimal Box330 { get; init; }

    /// <summary>Net VAT to pay.</summary>
    public required decimal Box340 { get; init; }

    /// <summary>Credit carried over to the next period.</summary>
    public required decimal Box350 { get; init; }

    /// <summary>The filed period box 310 comes from (<c>yyyy-MM-dd</c>); null when nothing was filed before this period.</summary>
    public string? CarriedInFrom { get; init; }

    public string? CarriedInTo { get; init; }

    /// <summary>True when this very period is filed: box 310 is the credit it was filed with.</summary>
    public required bool Filed { get; init; }

    /// <summary>Documents that saved no rate of their day, converted at today's rate.</summary>
    public required int AtTodaysRate { get; init; }

    /// <summary>Documents left out of the amounts (no rate of their day, no LBP currency now).</summary>
    public required int WithoutLbp { get; init; }
}

/// <summary>Sales or purchases of one currency.</summary>
public sealed record VatReportCurrencyDto
{
    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>Receipts or purchases counted.</summary>
    public required int Count { get; init; }

    /// <summary>Standard-rated, before VAT.</summary>
    public required decimal Standard { get; init; }

    public required decimal ZeroRated { get; init; }

    public required decimal Exempt { get; init; }

    public required decimal Vat { get; init; }

    /// <summary>VAT included.</summary>
    public required decimal Total { get; init; }
}

/// <summary>A VAT period the shop filed. The latest one not reopened locks every day up to its <see cref="To"/>.</summary>
public sealed record VatFilingDto
{
    public required int Id { get; init; }

    /// <summary><c>yyyy-MM-dd</c>, local days, both inclusive.</summary>
    public required string From { get; init; }

    public required string To { get; init; }

    /// <summary>The report's figures when it was filed, LBP.</summary>
    public required decimal OutputVatLbp { get; init; }

    public required decimal InputVatLbp { get; init; }

    /// <summary>Credit carried over from the previous period (box 310).</summary>
    public required decimal CarriedInLbp { get; init; }

    /// <summary>Output less carried-over credit less input: to pay (box 340), or negative, credit carried to the next period (box 350).</summary>
    public required decimal VatDueLbp { get; init; }

    /// <summary>The Ministry's declaration or receipt number.</summary>
    public string? Reference { get; init; }

    public required DateTime FiledAt { get; init; }

    public string? FiledBy { get; init; }

    /// <summary>Set when it was reopened: it locks nothing any more.</summary>
    public DateTime? ReopenedAt { get; init; }

    public string? ReopenReason { get; init; }
}

/// <summary>Marks a period as filed. It must be over (end before today) and start after the last filed day.</summary>
public sealed record VatFilingRequest
{
    public required DateOnly From { get; init; }

    public required DateOnly To { get; init; }

    [System.ComponentModel.DataAnnotations.StringLength(100)]
    public string? Reference { get; init; }

    /// <summary>Credit carried over from before (box 310), LBP. Null takes what the last filing handed on.</summary>
    [System.ComponentModel.DataAnnotations.Range(0, 1e15)]
    public decimal? CarriedInLbp { get; init; }
}

public sealed record VatReopenRequest
{
    [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.StringLength(500)]
    public string Reason { get; init; } = "";
}

/// <summary>
/// The shop's turnover over the last four quarters in pounds, against the LBP 5 billion at which VAT registration becomes compulsory.
/// <c>level</c>: <c>over</c> past it, <c>near</c> from 80%, else <c>ok</c> (always <c>ok</c> for a registered shop).
/// </summary>
public sealed record VatThresholdDto
{
    public required bool Registered { get; init; }
    public required decimal TurnoverLbp { get; init; }
    public required decimal ThresholdLbp { get; init; }
    /// <summary>First local day counted, yyyy-MM-dd.</summary>
    public required string From { get; init; }
    /// <summary>Last local day counted (today), yyyy-MM-dd.</summary>
    public required string To { get; init; }
    public required string Level { get; init; }
    /// <summary>Sales that kept no pound rate of their day, converted at today's rate.</summary>
    public required int AtTodaysRate { get; init; }
}
