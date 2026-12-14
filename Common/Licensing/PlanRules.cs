namespace Common.Licensing;

/// <summary>A part of the app that only the Pro plan includes. The name is also the stable id the API and the SPA use.</summary>
public enum ProFeature
{
    /// <summary>Stock levels, adjustments, low stock, stock value.</summary>
    Inventory,
    Suppliers,
    Purchases,
    AuditLog,
    /// <summary>The till sends payment requests to Whish itself (online payments). Taking Whish by hand is in every plan.</summary>
    OnlinePayments
}

/// <summary>
/// What each plan includes. One place, so the server's gates and the menu can never disagree.
/// Neither plan limits users, and either can cover several PCs (the key's seat count; see <see cref="PlanPrices"/>).
/// Data is never deleted because of the plan: on Basic the Pro pages are locked, and what they hold comes back on upgrade.
/// </summary>
public static class PlanRules
{
    public static bool Includes(LicensePlan plan, ProFeature feature) => plan == LicensePlan.Pro;
}
