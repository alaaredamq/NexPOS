namespace Cloud.Data;

/// <summary>
/// A shop owner (or a person the owner trusts) who signs in to the phone app. Belongs to exactly one client and can only
/// ever reach that client's shop. Separate from <see cref="AdminUser"/>, which is you.
/// <para>
/// Every login is either an <see cref="IsAdmin">admin</see> (sees every branch of the client) or belongs to one branch
/// (<see cref="SiteId"/>) and never reaches another: not its data, its changes, its logins, its menu orders or even its name. A login of
/// a client with no branch yet (online menu only) has neither until the first branch is added (<see cref="OwnerBranches"/>).
/// </para>
/// </summary>
public class OwnerUser
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;

    /// <summary>The one branch this login belongs to. Null for an admin, and for a login of a client that has no branch yet.</summary>
    public Guid? SiteId { get; set; }
    public Site? Site { get; set; }

    /// <summary>
    /// Sees every branch, and the total. Only you set it, in the console, at the owner's request; it opens no data by itself, because the
    /// branch keys are not the cloud's to give: the admin types each branch's recovery code once (<see cref="OwnerBranchKey"/>).
    /// </summary>
    public bool IsAdmin { get; set; }
    /// <summary>Lower-case; the sign-in name. Unique across all clients.</summary>
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSignInAt { get; set; }

    /// <summary>What this login may do (see <see cref="OwnerPermissions"/>). Logins made before roles existed keep everything.</summary>
    public int Permissions { get; set; } = (int)OwnerPermissions.All;

    public OwnerPermissions Can => (OwnerPermissions)Permissions;

    // ---- password-unlocked logins (Sync/LoginKey.cs) ----
    // Set when the login was made (or its password set) on the shop PC: its password also opens the shop's data, so the phone needs no
    // recovery code. PasswordHash then holds the hash of the device's proof, not of the password, which the cloud never sees.
    // All three are null for a login made in the console; resetting its password there clears them again.

    /// <summary>PBKDF2 salt (base64) the device stretches the password with.</summary>
    public string? KeySalt { get; set; }
    public int? KeyIterations { get; set; }
    /// <summary>The shop key locked with the password (<c>e1.</c> blob). The cloud cannot open it.</summary>
    public string? WrappedKey { get; set; }

    /// <summary>
    /// The password also opens data, so the device signs in with a proof, never the password. A branch login holds its one key in
    /// <see cref="WrappedKey"/>; an admin's keys are in <see cref="OwnerBranchKey"/> rows, one per branch it added.
    /// </summary>
    public bool UnlocksWithPassword => KeySalt is not null && KeyIterations is not null && (WrappedKey is not null || IsAdmin);
}

/// <summary>
/// What a phone login may see and do. The cloud enforces it: a table the login may not read is never handed out, and a kind of change
/// it may not make is never queued. (The phone app also hides what a login cannot use, but that is only a courtesy.)
/// Limits work per table, because every row is one encrypted blob: <see cref="Stock"/> includes product cost prices, so a login that can
/// read stock can in principle read costs. <see cref="Financials"/> hides them in the app and opens the cash drawer.
/// </summary>
[Flags]
public enum OwnerPermissions
{
    None = 0,

    /// <summary>Receipts and what was sold (Today, Sales, Reports without profit).</summary>
    Sales = 1,

    /// <summary>Products, categories and stock levels.</summary>
    Stock = 2,

    /// <summary>Customers, what they owe, and suppliers.</summary>
    Debts = 4,

    /// <summary>Add products, customers and suppliers.</summary>
    Add = 8,

    /// <summary>Edit products and adjust stock.</summary>
    Edit = 16,

    /// <summary>Profit, cost prices, margins and the cash drawer. Only the app hides costs; the cash drawer's tables are withheld.</summary>
    Financials = 32,

    All = Sales | Stock | Debts | Add | Edit | Financials,
}

/// <summary>The three ready-made roles the portal offers.</summary>
public static class OwnerRoles
{
    public const string Owner = "owner";
    public const string Manager = "manager";
    public const string Staff = "staff";

    public static OwnerPermissions For(string? role) => role?.ToLowerInvariant() switch
    {
        Manager => OwnerPermissions.Sales | OwnerPermissions.Stock | OwnerPermissions.Debts | OwnerPermissions.Add | OwnerPermissions.Edit,
        Staff => OwnerPermissions.Sales | OwnerPermissions.Stock,
        _ => OwnerPermissions.All,
    };

    /// <summary>The preset these permissions match, or "custom".</summary>
    public static string NameOf(OwnerPermissions p) =>
        p == For(Owner) ? Owner : p == For(Manager) ? Manager : p == For(Staff) ? Staff : "custom";

    /// <summary>The tables a login with these permissions may read. Currencies and payment methods are only names, so everyone gets them.</summary>
    public static bool MayRead(OwnerPermissions p, string table) => table switch
    {
        "Currencies" or "PaymentMethods" => true,
        "Receipts" or "ReceiptItems" => p.HasFlag(OwnerPermissions.Sales),
        "Products" or "ProductCategories" => p.HasFlag(OwnerPermissions.Stock),
        "Customers" or "CustomerDebtTransactions" or "Suppliers" => p.HasFlag(OwnerPermissions.Debts),
        "CashDrawerSession" or "CashDrop" or "Orders" or "Users" => p.HasFlag(OwnerPermissions.Financials),
        _ => p == OwnerPermissions.All, // anything else: owner only
    };

    /// <summary>The permission each kind of change needs.</summary>
    public static OwnerPermissions NeededFor(string commandType) => commandType switch
    {
        "customer.create" or "supplier.create" or "product.create" => OwnerPermissions.Add,
        "product.update" or "stock.adjust" => OwnerPermissions.Edit,
        _ => OwnerPermissions.All,
    };
}

/// <summary>
/// One branch's shop key, locked with an admin's password (same scheme as <see cref="OwnerUser.WrappedKey"/>; the salt and count are the
/// admin's). Added from the admin's own phone or website after they typed that branch's recovery code, so one sign-in opens every branch.
/// The cloud cannot open it. A branch PC never sees it.
/// </summary>
public class OwnerBranchKey
{
    public int Id { get; set; }
    public int OwnerUserId { get; set; }
    public OwnerUser OwnerUser { get; set; } = null!;
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    public string WrappedKey { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Who may reach which branch. One place, so the owner API, the menu and the shop PC's login list all follow the same rule.</summary>
public static class OwnerBranches
{
    /// <summary>Whether this login may open that branch at all.</summary>
    public static bool MayOpen(OwnerUser user, Site site)
        => site.ClientId == user.ClientId && !site.IsDisabled && (user.IsAdmin || user.SiteId == site.Id);

    /// <summary>The branch code printed in receipt and invoice numbers: none for the first branch (its numbers stay as they are), <c>B2</c>, <c>B3</c>... after.</summary>
    public static string? Code(int branchNumber) => branchNumber > 1 ? "B" + branchNumber : null;
}

/// <summary>One signed-in phone. Only the token's hash is stored, so a leaked control database cannot be used to sign in.</summary>
public class OwnerSession
{
    public int Id { get; set; }
    public int OwnerUserId { get; set; }
    public OwnerUser OwnerUser { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public enum CommandStatus
{
    /// <summary>Waiting for the shop PC to ask.</summary>
    Queued = 0,
    /// <summary>Handed to the shop PC; no answer yet.</summary>
    Delivered = 1,
    Applied = 2,
    /// <summary>The shop PC refused it (see the result code). Final.</summary>
    Rejected = 3,
    /// <summary>The owner withdrew it before the shop PC took it.</summary>
    Discarded = 4,
}

/// <summary>
/// One change the owner asked for from the phone, waiting for (or finished with) the shop PC. The cloud never edits the
/// shop's data itself: the shop PC is the single source of truth, so there is nothing to reconcile.
/// </summary>
public class SiteCommand
{
    public Guid Id { get; set; }
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    /// <summary>For example <c>customer.create</c>.</summary>
    public string Type { get; set; } = "";
    public string PayloadJson { get; set; } = "";
    /// <summary>Chosen by the phone. Sending the same key twice for one shop returns the first command, so a retry on bad mobile data cannot add something twice.</summary>
    public string IdempotencyKey { get; set; } = "";
    public int OwnerUserId { get; set; }
    public string RequestedBy { get; set; } = "";
    public CommandStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ResultCode { get; set; }
    public string? ResultMessage { get; set; }
    public string? ResultDataJson { get; set; }
}
