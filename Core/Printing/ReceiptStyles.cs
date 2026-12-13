namespace Core.Printing;

/// <summary>
/// The looks a customer's receipt can be printed in, picked on the Store settings page and kept in
/// <see cref="Core.Entities.Configuration.StoreSettings.ReceiptStyle"/>. A style changes how the receipt is laid out, never what it says:
/// every style prints the same store details, items, VAT and payment lines.
/// </summary>
public static class ReceiptStyles
{
    /// <summary>The printer's own letters, centred header. The only style that goes out as text (fastest), and what a shop starts with.</summary>
    public const string Classic = "classic";

    /// <summary>Left-aligned, big store name and total, thin lines.</summary>
    public const string Modern = "modern";

    /// <summary>White on black bands for the store name and the total.</summary>
    public const string Bold = "bold";

    /// <summary>Serif letters, dotted leaders, double rules.</summary>
    public const string Elegant = "elegant";

    /// <summary>One line per item and small letters: the shortest slip.</summary>
    public const string Compact = "compact";

    /// <summary>Items in a ruled table with item, quantity, price and total columns.</summary>
    public const string Table = "table";

    /// <summary>Every style, in the order the settings page shows them.</summary>
    public static readonly IReadOnlyList<string> All = [Classic, Modern, Bold, Elegant, Compact, Table];

    /// <summary>The same list as a pattern, for request validation.</summary>
    public const string Pattern = "^(classic|modern|bold|elegant|compact|table)$";

    /// <summary>The style to use for a stored value: an empty or unknown one (a newer version's style after a downgrade) prints as Classic.</summary>
    public static string Normalize(string? value)
    {
        var name = value?.Trim().ToLowerInvariant();
        return name is not null && All.Contains(name) ? name : Classic;
    }
}
