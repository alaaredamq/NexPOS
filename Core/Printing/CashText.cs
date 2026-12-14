using System.Globalization;
using Core.Entities.Sales;

namespace Core.Printing;

/// <summary>An amount of cash on paper: <c>$12.50</c>, <c>800,000 LBP</c>. Latin letters only, so a slip that printed as text still does.</summary>
public static class CashText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Money(decimal amount, string? code, string? notation)
    {
        var sign = amount < 0 ? "-" : string.Empty;
        amount = Math.Abs(amount);
        // Pounds have no cents worth printing; other currencies keep theirs.
        if (string.Equals(code, "LBP", StringComparison.OrdinalIgnoreCase)) return $"{sign}{amount.ToString("#,0.##", Inv)} LBP";
        var symbol = !string.IsNullOrEmpty(notation) && notation.All(char.IsAscii) ? notation : null;
        if (symbol is null && string.IsNullOrEmpty(code)) symbol = "$";
        return symbol is not null ? $"{sign}{symbol}{amount.ToString("F2", Inv)}" : $"{sign}{amount.ToString("N2", Inv)} {code}";
    }

    public static string Money(decimal amount, Currency? currency) => Money(amount, currency?.Code, currency?.Notation);
}
