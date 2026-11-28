namespace Core.Enum;

/// <summary>How a supplier's invoice shows VAT, as the purchase was typed in. Only a VAT-registered shop records any.</summary>
public enum PurchaseVatMode
{
    /// <summary>No VAT on the invoice (a supplier that is not registered, or a shop that is not).</summary>
    None = 0,

    /// <summary>The costs are before VAT and the invoice adds it at the bottom (the usual supplier invoice): the total owed includes it.</summary>
    Added = 1,

    /// <summary>The costs already include VAT: the total does not change, the VAT is the part of it inside the prices.</summary>
    Included = 2,
}
