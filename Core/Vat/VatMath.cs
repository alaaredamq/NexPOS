using Core.Enum;

namespace Core.Vat;

/// <summary>One line of a sale as VAT sees it: what it sells for (price × quantity, VAT included) and how VAT applies to it.</summary>
public sealed record VatLineInput(decimal Gross, VatTreatment Treatment);

/// <param name="Treatment">As the line was sold.</param>
/// <param name="Rate">The VAT rate as a fraction (0.11), 0 for zero-rated and exempt.</param>
/// <param name="Paid">What the customer paid for the line: its gross minus its share of the sale's discount, VAT included.</param>
/// <param name="Vat">The VAT inside <paramref name="Paid"/>, rounded to cents.</param>
public sealed record VatLineResult(VatTreatment Treatment, decimal Rate, decimal Paid, decimal Vat);

/// <param name="Total">The sale's VAT: the lines' unrounded VAT added up and rounded once, so it is never a cent off the sale's real VAT.</param>
public sealed record VatBreakdown(IReadOnlyList<VatLineResult> Lines, decimal Total);

/// <summary>
/// VAT of a sale whose prices include it (shelf prices in Lebanon include VAT): the total the customer pays does not change,
/// the VAT is the part of it that belongs to the state. Pure functions, so the rules are tested on their own.
/// </summary>
public static class VatMath
{
    /// <summary>A product's own setting wins; none means its category's.</summary>
    public static VatTreatment Resolve(VatTreatment? product, VatTreatment category) => product ?? category;

    /// <summary>The rate of a treatment as a fraction: the standard rate (percent) for standard lines, 0 otherwise.</summary>
    public static decimal RateOf(VatTreatment treatment, decimal standardPercent)
        => treatment == VatTreatment.Standard ? standardPercent / 100m : 0m;

    /// <summary>
    /// VAT added on top of prices that exclude it (a supplier's invoice): the discount is shared across the lines as in
    /// <see cref="Included"/>, each line's VAT is its rate times what is left of it, and the total is rounded once.
    /// <see cref="VatLineResult.Paid"/> is the line's net after its discount share, before VAT.
    /// </summary>
    public static VatBreakdown Added(IReadOnlyList<VatLineInput> lines, decimal discount, decimal standardPercent)
    {
        var shares = ShareDiscount(lines, discount);
        var results = new List<VatLineResult>(lines.Count);
        var total = 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            var net = lines[i].Gross - shares[i];
            var rate = RateOf(lines[i].Treatment, standardPercent);
            var vat = net * rate;
            total += vat;
            results.Add(new VatLineResult(lines[i].Treatment, rate, net, Math.Round(vat, 2, MidpointRounding.AwayFromZero)));
        }

        return new VatBreakdown(results, Math.Round(total, 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>A discount split over the lines by what they sell for, cent-rounded, the last line taking what rounding leaves (a negative one is a surcharge).</summary>
    public static decimal[] ShareDiscount(IReadOnlyList<VatLineInput> lines, decimal discount)
    {
        var gross = lines.Sum(l => l.Gross);
        discount = gross <= 0 ? 0 : Math.Min(discount, gross);
        var shares = new decimal[lines.Count];
        var shared = 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            shares[i] = i == lines.Count - 1
                ? discount - shared
                : gross == 0 ? 0 : Math.Round(discount * lines[i].Gross / gross, 2, MidpointRounding.AwayFromZero);
            shared += shares[i];
        }
        return shares;
    }

    /// <summary>
    /// The VAT inside a sale. <paramref name="discount"/> is the lines' total minus what the customer paid: a discount, a total
    /// the cashier lowered, or - negative - a total raised for cash rounding. It is shared across the lines in proportion to
    /// what they sell for, cent-rounded, the last line taking what rounding leaves so the shares add up exactly; each line's
    /// VAT is then the VAT inside what was really paid for it.
    /// </summary>
    public static VatBreakdown Included(IReadOnlyList<VatLineInput> lines, decimal discount, decimal standardPercent)
    {
        var shares = ShareDiscount(lines, discount);
        var results = new List<VatLineResult>(lines.Count);
        var total = 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var paid = line.Gross - shares[i];
            var rate = RateOf(line.Treatment, standardPercent);
            var vat = rate == 0 ? 0 : paid * rate / (1 + rate);
            total += vat;
            results.Add(new VatLineResult(line.Treatment, rate, paid, Math.Round(vat, 2, MidpointRounding.AwayFromZero)));
        }

        return new VatBreakdown(results, Math.Round(total, 2, MidpointRounding.AwayFromZero));
    }
}
