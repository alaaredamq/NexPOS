using Common.Licensing;

namespace Web.Helpers;

/// <summary>
/// One page a user can navigate to. <see cref="Permissions"/> is any-of; empty means every signed-in user.
/// <see cref="Group"/> is the key of the menu group the page sits in (null: a top-level entry of its own).
/// <see cref="AlsoActiveOn"/> lists extra controllers that should light this entry up in the rail.
/// <see cref="Feature"/> puts the page in the Pro plan: on Basic it stays in the menu with a lock and opens the upgrade
/// screen. Put the same <c>[RequirePlan]</c> on its controllers.
/// </summary>
public sealed record NavPage(
    string Controller,
    string LabelKey,
    string Icon,
    string? Group,
    string[] Permissions,
    string[]? AlsoActiveOn = null,
    ProFeature? Feature = null)
{
    public string Action => "Index";

    /// <summary>True when the shop's plan does not include this page.</summary>
    public bool IsLockedOn(LicensePlan plan) => Feature is { } feature && !PlanRules.Includes(plan, feature);

    public bool IsActiveFor(string? controller) =>
        string.Equals(controller, Controller, StringComparison.OrdinalIgnoreCase)
        || (AlsoActiveOn?.Contains(controller, StringComparer.OrdinalIgnoreCase) ?? false);
}

/// <summary>
/// A folder of the menu. <see cref="Parent"/> nests it in another group (Settings, then Money), which gives the menu its
/// third level: group, sub-group, page. A group with nothing the user may open is not shown.
/// </summary>
public sealed record NavGroup(string Key, string LabelKey, string Icon, string? Parent = null);

/// <summary>
/// Every page in the app, in menu order, and the groups they sit in. The React rail, the Razor sidebar and both Ctrl+K
/// palettes render from this, filtered to what the signed-in user's role grants (the grants themselves are the Permission
/// rows kept in step by RoleAccessService), so a user can never be offered a page that would bounce them to "access denied".
/// Adding a page means adding it here and putting the same permission on its controller. A group sits in the menu where
/// its first page is in <see cref="All"/>.
/// </summary>
public static class NavCatalog
{
    public const string SalesGroup = "Sales", ProductsGroup = "Products", StockGroup = "Stock",
        ReportsGroup = "Reports", SettingsGroup = "Settings", MoneyGroup = "Money";

    public static IReadOnlyList<NavGroup> Groups { get; } = new[]
    {
        new NavGroup(SalesGroup, "NavGroup_Sales", "fa-shopping-cart"),
        new NavGroup(ProductsGroup, "NavGroup_Products", "fa-box"),
        new NavGroup(StockGroup, "NavGroup_Stock", "fa-warehouse"),
        new NavGroup(ReportsGroup, "NavGroup_Reports", "fa-chart-bar"),
        new NavGroup(SettingsGroup, "NavGroup_Settings", "fa-cog"),
        new NavGroup(MoneyGroup, "NavGroup_Money", "fa-coins", Parent: SettingsGroup),
    };

    public static NavGroup? FindGroup(string? key) => key is null ? null : Groups.FirstOrDefault(g => g.Key == key);

    /// <summary>The groups a page sits in, outermost first (Settings, Money for the Taxes page); empty for a top-level page.</summary>
    public static IReadOnlyList<NavGroup> TrailOf(NavPage page)
    {
        var trail = new List<NavGroup>();
        for (var group = FindGroup(page.Group); group is not null; group = FindGroup(group.Parent)) trail.Insert(0, group);
        return trail;
    }

    private static string[] P(params string[] permissions) => permissions;

    public static IReadOnlyList<NavPage> All { get; } = new[]
    {
        new NavPage("POS", "PointOfSale", "fa-cash-register", null, P(), new[] { "Home" }),
        new NavPage("Dashboard", "Dashboard", "fa-tachometer-alt", null, P(PermissionHelper.Permissions.Dashboard_View)),

        // Sales
        new NavPage("Orders", "Orders", "fa-shopping-cart", SalesGroup, P(PermissionHelper.Permissions.Orders_View)),
        new NavPage("Receipts", "Receipts", "fa-receipt", SalesGroup, P(PermissionHelper.Permissions.Sales_View)),
        // React-only page: returns against sales (credit notes).
        new NavPage("CreditNotes", "Nav_CreditNotes", "fa-undo", SalesGroup, P(PermissionHelper.Permissions.Sales_View)),
        // Sales.Manage: a cashier opens their own drawer (the API shows them only their own sessions).
        new NavPage("CashDrawer", "CashDrawer", "fa-vault", SalesGroup, P(PermissionHelper.Permissions.Sales_View, PermissionHelper.Permissions.Sales_Manage)),
        // React-only page: the shop's Whish Money account (balance, movements, ticking off). Every plan.
        new NavPage("Wallet", "WhishWallet", "fa-wallet", SalesGroup, P(PermissionHelper.Permissions.PaymentMethods_View)),

        new NavPage("Customers", "Customers", "fa-users", null, P(PermissionHelper.Permissions.Customers_View)),
        // Running costs (rent, salaries, the generator): every plan.
        new NavPage("Expenses", "Nav_Expenses", "fa-money-bill-wave", null, P(PermissionHelper.Permissions.Expenses_View)),
        // Employees and their pay (salaries and advances are paid as expenses). Every plan, like expenses.
        new NavPage("Employees", "Nav_Employees", "fa-users", null, P(PermissionHelper.Permissions.Employees_View)),

        // Products
        // Products is also the stock page: the Inventory page was folded into it (Dec 2026). Its stock tools stay Pro + Inventory.*,
        // and the old Inventory controller still lights this entry up.
        new NavPage("Products", "Products", "fa-box", ProductsGroup, P(PermissionHelper.Permissions.Products_View), new[] { "Inventory" }),
        new NavPage("Categories", "Categories", "fa-tags", ProductsGroup, P(PermissionHelper.Permissions.Categories_View)),
        new NavPage("ProductDisplayOrder", "ProductDisplayOrder", "fa-sort-amount-down", ProductsGroup, P(PermissionHelper.Permissions.MainScreenProducts_Manage)),
        // React-only page: sections for the shop's public online menu (no Razor version).
        new NavPage("OnlineMenu", "OnlineMenu", "fa-utensils", ProductsGroup, P(PermissionHelper.Permissions.Products_Edit)),

        // Stock & purchasing
        // Donations: goods (stock out, no sale) or money given away. Every plan, like stock counts.
        new NavPage("Donations", "Nav_Donations", "fa-tags", StockGroup, P(PermissionHelper.Permissions.Products_View)),
        // Expiry dates: every plan, like stock counts (a product's stock split by the day it expires, and the alerts).
        new NavPage("ExpiryDates", "Nav_ExpiryDates", "fa-calendar-times", StockGroup, P(PermissionHelper.Permissions.Products_View)),
        new NavPage("Suppliers", "Suppliers", "fa-truck", StockGroup, P(PermissionHelper.Permissions.Suppliers_View), Feature: ProFeature.Suppliers),
        new NavPage("Purchases", "Purchases", "fa-file-invoice", StockGroup, P(PermissionHelper.Permissions.Purchases_View), Feature: ProFeature.Purchases),

        // Reports: every report of the shop lives here (sales now; VAT and profit & loss as they land).
        new NavPage("Reports", "SalesReport", "fa-chart-bar", ReportsGroup, P(PermissionHelper.Permissions.Reports_View)),
        // The VAT return: every plan, any period (VAT is owed whatever the plan).
        new NavPage("VatReport", "Nav_VatReport", "fa-percentage", ReportsGroup, P(PermissionHelper.Permissions.Reports_View)),
        // Profit and loss: every plan, any period.
        new NavPage("ProfitLoss", "Nav_ProfitLoss", "fa-chart-line", ReportsGroup, P(PermissionHelper.Permissions.Reports_View)),
        // One product over a period: sales, profit, stock movement (same period rules as the sales report).
        new NavPage("ProductReport", "Nav_ProductReport", "fa-box", ReportsGroup, P(PermissionHelper.Permissions.Reports_View)),
        // The closed drawer sessions and their Z reports (a cashier sees only their own).
        new NavPage("CashDrawerHistory", "Nav_ZReports", "fa-clipboard-list", ReportsGroup, P(PermissionHelper.Permissions.Sales_View, PermissionHelper.Permissions.Sales_Manage)),

        // Settings
        new NavPage("Settings", "Nav_StoreSettings", "fa-cog", SettingsGroup, P(PermissionHelper.Permissions.Settings_Manage)),
        new NavPage("Users", "Users", "fa-user-cog", SettingsGroup, P(PermissionHelper.Permissions.Users_View)),
        // Settings, then Money: the pages that share the money module's tab bar.
        new NavPage("Currency", "Nav_Currencies", "fa-coins", MoneyGroup, P(PermissionHelper.Permissions.Currency_View)),
        new NavPage("ExchangeRates", "Nav_ExchangeRates", "fa-exchange-alt", MoneyGroup, P(PermissionHelper.Permissions.Currency_View)),
        new NavPage("Tax", "Nav_Taxes", "fa-percentage", MoneyGroup, P(PermissionHelper.Permissions.Tax_View)),
        new NavPage("Discounts", "Nav_Discounts", "fa-tag", MoneyGroup, P(PermissionHelper.Permissions.Discounts_View)),
        new NavPage("PaymentMethods", "Nav_PaymentMethods", "fa-credit-card", MoneyGroup, P(PermissionHelper.Permissions.PaymentMethods_View)),
        new NavPage("CodeLists", "Nav_CodeLists", "fa-list", MoneyGroup, P(PermissionHelper.Permissions.Settings_View, PermissionHelper.Permissions.Settings_Manage)),
        new NavPage("Notifications", "Notifications", "fa-bell", SettingsGroup, P()),
        new NavPage("Backup", "Backup", "fa-database", SettingsGroup, P(PermissionHelper.Permissions.Backup_View)),
        new NavPage("AuditLogs", "AuditLog", "fa-clipboard-list", SettingsGroup, P(PermissionHelper.Permissions.AuditLogs_View), Feature: ProFeature.AuditLog),
        new NavPage("License", "License_Title", "fa-key", SettingsGroup, P(PermissionHelper.Permissions.License_Manage)),
    };

    /// <summary>The pages this user may open, in menu order.</summary>
    public static List<NavPage> VisibleTo(System.Security.Claims.ClaimsPrincipal user) =>
        All.Where(p => p.Permissions.Length == 0 || PermissionHelper.HasAnyPermission(user, p.Permissions)).ToList();
}
