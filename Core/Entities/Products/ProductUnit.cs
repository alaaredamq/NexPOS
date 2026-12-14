namespace Core.Entities.Products;

/// <summary>
/// Defines the unit types for products (piece, kilo, litre, square meter, etc.)
/// </summary>
public static class ProductUnit
{
    public const string Piece = "piece";
    public const string Kilogram = "kg";
    public const string Liter = "liter";
    public const string Pound = "lb";
    public const string Gallon = "gallon";
    public const string Box = "box";
    public const string Pack = "pack";
    /// <summary>Stored with the real "²", because receipts and lists print the stored unit as it is.</summary>
    public const string SquareMeter = "m\u00b2";

    /// <summary>The units a product can be given today. Pound, gallon, box and pack are no longer offered (a pack is a product of its own,
    /// see <see cref="Product.SharesSingleStock"/>), but a product that already has one keeps it and sells as before.</summary>
    public static string[] GetOfferedUnits() => new[] { Piece, Kilogram, Liter, SquareMeter };
    
    /// <summary>
    /// Gets every unit a product may hold, the retired ones included
    /// </summary>
    public static string[] GetAllUnits() => new[]
    {
        Piece,
        Kilogram,
        Liter,
        SquareMeter,
        Pound,
        Gallon,
        Box,
        Pack
    };

    private static readonly HashSet<string> SquareMeterSpellings = new(StringComparer.OrdinalIgnoreCase)
        { SquareMeter, "m2", "sqm", "sq m", "square meter", "square metre" };

    /// <summary>
    /// Checks if the unit is an area (square meter), however it is spelled
    /// </summary>
    public static bool IsAreaUnit(string? unit) => unit is not null && SquareMeterSpellings.Contains(unit.Trim());

    /// <summary>
    /// The unit as it is stored: "m2" typed in a file or sent by another program is the square meter; anything else stays as given
    /// </summary>
    public static string? Normalize(string? unit) => IsAreaUnit(unit) ? SquareMeter : unit;
    
    /// <summary>
    /// Checks if the unit is a weight-based unit (kg, lb)
    /// </summary>
    public static bool IsWeightUnit(string? unit) => 
        unit == Kilogram || unit == Pound;
    
    /// <summary>
    /// Checks if the unit is a volume-based unit (liter, gallon)
    /// </summary>
    public static bool IsVolumeUnit(string? unit) => 
        unit == Liter || unit == Gallon;
    
    /// <summary>
    /// Checks if the unit requires decimal quantities (weight/volume/area units)
    /// </summary>
    public static bool RequiresDecimalQuantity(string? unit) => 
        IsWeightUnit(unit) || IsVolumeUnit(unit) || IsAreaUnit(unit);
    
    /// <summary>
    /// Validates if the provided unit is a valid unit type
    /// </summary>
    public static bool IsValidUnit(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
            return true; // Unit is optional
        
        return GetAllUnits().Contains(unit, StringComparer.OrdinalIgnoreCase);
    }
}
