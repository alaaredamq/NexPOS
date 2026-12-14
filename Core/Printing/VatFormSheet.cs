namespace Core.Printing;

/// <summary>One box of the declaration: its number, its line in English and Arabic, and its figures (null where the box has none).</summary>
/// <param name="Amount">Column 1, the amount before VAT.</param>
/// <param name="VatDue">Column 2, the VAT due.</param>
/// <param name="VatDeductible">Column 3, the VAT that can be deducted.</param>
/// <param name="Total">A total line, set apart.</param>
public sealed record VatFormLine(string Box, string Label, string Arabic, string? Amount, string? VatDue, string? VatDeductible, bool Total = false);

/// <summary>One line of the tax calculation (boxes 300 to 350): one figure each.</summary>
public sealed record VatFormResultLine(string Box, string Label, string Arabic, string Value, bool Total = false);

/// <summary>
/// The VAT declaration (form ق1-2, part one) as an A4 worksheet to copy onto the Ministry of Finance's form: the boxes the app fills, in
/// whole Lebanese pounds. It is the shop's own working paper, not the official form.
/// </summary>
public sealed record VatFormSheet(
    string StoreName,
    string? VatNumber,
    string PeriodFrom,
    string PeriodTo,
    IReadOnlyList<VatFormLine> Lines,
    IReadOnlyList<VatFormResultLine> Result,
    IReadOnlyList<string> Notes)
{
    public string FileName => $"vat-form_{PeriodFrom.Replace("-", "")}_{PeriodTo.Replace("-", "")}.pdf";
}
