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

    public required decimal OutputVatLbp { get; init; }

    public required decimal InputVatLbp { get; init; }

    /// <summary>Output minus input: to pay for the period, or (negative) to carry forward.</summary>
    public required decimal VatDueLbp { get; init; }

    public required IReadOnlyList<VatReportCurrencyDto> Sales { get; init; }

    public required IReadOnlyList<VatReportCurrencyDto> Purchases { get; init; }

    /// <summary>Expenses whose bill carried VAT (input VAT too).</summary>
    public required IReadOnlyList<VatReportCurrencyDto> Expenses { get; init; }

    /// <summary>Sales with VAT saved without an LBP figure (no LBP currency then): not in <see cref="OutputVatLbp"/>.</summary>
    public required int SalesMissingLbp { get; init; }

    public required int PurchasesMissingLbp { get; init; }

    /// <summary>Purchases and expenses with VAT but no VAT number of the supplier or payee: their VAT may not be reclaimable.</summary>
    public required int PurchasesWithoutSupplierVatNumber { get; init; }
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
