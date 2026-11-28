using Core.Entities.Sales;
using Core.Enum;

namespace Core.Vat;

/// <summary>
/// What a receipt says about VAT, worked out once from what the sale stored so the printed slip, the receipt page and the
/// HTML copy read the same. Only for a sale made by a VAT-registered shop (<see cref="Receipt.TaxIncluded"/>).
/// </summary>
/// <param name="RatePercent">The standard rate the sale used (11), or null when no line was standard-rated.</param>
/// <param name="Vat">The VAT inside the total.</param>
/// <param name="TotalExcludingVat">The total minus its VAT.</param>
/// <param name="VatLbp">The VAT in Lebanese pounds at the day's rate, when the shop had an LBP currency.</param>
/// <param name="HasZeroRated">Some line was zero-rated (marked Z).</param>
/// <param name="HasExempt">Some line was exempt (marked E).</param>
public sealed record ReceiptVat(decimal? RatePercent, decimal Vat, decimal TotalExcludingVat, decimal? VatLbp, bool HasZeroRated, bool HasExempt)
{
    /// <summary>Null for a receipt without VAT (from before VAT, or a shop that is not registered).</summary>
    public static ReceiptVat? Of(Receipt receipt)
    {
        if (!receipt.TaxIncluded) return null;
        var items = receipt.ReceiptItems.Where(i => !i.IsDeleted).ToList();
        var standard = items.FirstOrDefault(i => i.VatTreatment == VatTreatment.Standard);
        return new ReceiptVat(
            standard is null ? null : Math.Round(standard.TaxRate * 100m, 2),
            receipt.TaxAmount,
            receipt.TotalAmount - receipt.TaxAmount,
            receipt.TaxAmountLbp,
            items.Any(i => i.VatTreatment == VatTreatment.ZeroRated),
            items.Any(i => i.VatTreatment == VatTreatment.Exempt));
    }

    /// <summary>The letter a receipt line carries: Z zero-rated, E exempt, none for standard (the usual case).</summary>
    public static string? Mark(VatTreatment? treatment) => treatment switch
    {
        VatTreatment.ZeroRated => "Z",
        VatTreatment.Exempt => "E",
        _ => null,
    };

    /// <summary>"11%" (no trailing zeros).</summary>
    public string RateText => RatePercent is { } r ? $"{r.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%" : "";
}
