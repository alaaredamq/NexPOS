using Core.Enum;

namespace Core.Vat;

/// <summary>A <see cref="VatTreatment"/> as the API spells it: <c>Standard</c>, <c>ZeroRated</c>, <c>Exempt</c>.</summary>
public static class VatNames
{
    /// <summary>For a request's <c>[RegularExpression]</c>.</summary>
    public const string Pattern = "^(Standard|ZeroRated|Exempt)$";

    public static string Name(VatTreatment treatment) => treatment.ToString();

    public static string? Name(VatTreatment? treatment) => treatment?.ToString();

    /// <summary>Null or blank is null ("not set"); anything else must be one of the three names.</summary>
    public static VatTreatment? Parse(string? name)
        => string.IsNullOrWhiteSpace(name) ? null
            : System.Enum.TryParse<VatTreatment>(name.Trim(), ignoreCase: false, out var t) && System.Enum.IsDefined(t) ? t
            : throw new ArgumentException($"Unknown VAT treatment '{name}'.");
}
