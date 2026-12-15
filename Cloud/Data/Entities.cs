namespace Cloud.Data;

/// <summary>Someone who can sign in to the admin portal (you, and later anyone who helps you). Not a client.</summary>
public class AdminUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>A shop you sell to. Owns sites (installations) and one online subscription.</summary>
public class Client
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>
    /// False for a shop that only runs the POS offline (it bought a licence, not Online): it has no branch to connect, so the portal
    /// does not ask for one. Clients made before this existed use Online.
    /// </summary>
    public bool HasOnline { get; set; } = true;
    /// <summary>
    /// False for a shop that bought only the online menu: it has Online (paid months) but no Coduo POS, so no branch to connect and no
    /// licence key. Clients made before this existed have the POS. See <see cref="ClientKinds"/>.
    /// </summary>
    public bool HasPos { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    /// <summary>The highest <see cref="Site.BranchNumber"/> ever given to this client's branches, so a removed branch's number is never handed out again.</summary>
    public int LastBranchNumber { get; set; }

    public Subscription? Subscription { get; set; }
    public List<Site> Sites { get; set; } = [];
    public List<ClientEvent> Events { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
    public List<License> Licenses { get; set; } = [];
}

/// <summary>The paid "Online" service for one client. It gates the cloud mirror only; the till itself never depends on it.</summary>
public class Subscription
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public string Plan { get; set; } = "Online";
    public DateTime StartsAt { get; set; }
    /// <summary>UTC. Last moment the subscription is fully active; a grace week follows (see SubscriptionRules).</summary>
    public DateTime ExpiresAt { get; set; }
    public bool IsSuspended { get; set; }
}

/// <summary>
/// One installation (one till = one local database = one mirror database). The mirror lives in its own file,
/// named after <see cref="Id"/>, so no client's data can ever share a database with another's.
/// </summary>
public class Site
{
    public Guid Id { get; set; }
    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public string Name { get; set; } = "";
    /// <summary>
    /// 1 for the client's first branch, then 2, 3... in the order they were added; never reused, so a branch keeps its number (and the
    /// code in its receipt and invoice numbers, see <see cref="OwnerBranches.Code"/>) even when an earlier branch is removed.
    /// </summary>
    public int BranchNumber { get; set; } = 1;
    /// <summary>The till's license Machine ID, kept as a reference for support. Not used for authentication.</summary>
    public string? MachineId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSyncAt { get; set; }
    /// <summary>The last time this till contacted the cloud for any reason (a data push or its regular check-in). Health is judged on this, not on LastSyncAt, because a quiet shop sends no data.</summary>
    public DateTime? LastSeenAt { get; set; }
    public long LastThroughSeq { get; set; }
    public string? LastSchemaVersion { get; set; }
    /// <summary>Set from the portal; the till sees it in its next acknowledgement and re-sends everything.</summary>
    public bool ResyncRequested { get; set; }
    /// <summary>
    /// The shop's licence plan (<c>Basic</c> or <c>Pro</c>), read from the signed licence key the till hands over on its check-in after the
    /// issuer's signature was verified here; null until a till that sends its key has checked in. The phone and the owner website show
    /// only what it includes; the shop PC itself refuses a Pro change.
    /// </summary>
    public string? ShopPlan { get; set; }
    /// <summary>From the same verified key: <c>Full</c>, <c>Provisional</c> or <c>Trial</c>. For the admin portal.</summary>
    public string? ShopLicenseKind { get; set; }
    /// <summary>From the same verified key: Full = last day of the updates plan; Provisional/Trial = the day it expires.</summary>
    public DateOnly? ShopLicenseUntil { get; set; }
    /// <summary>From the same verified key: how many PCs the package covers (always 1 on Basic).</summary>
    public int? ShopLicenseSeats { get; set; }
    public bool IsDisabled { get; set; }

    public List<DeviceToken> Tokens { get; set; } = [];
    public List<EnrollmentCode> EnrollmentCodes { get; set; } = [];
    public List<SiteHeartbeat> Heartbeats { get; set; } = [];
}

/// <summary>The credential a till uses. Only a SHA-256 hash is stored; the token itself is shown once, at issue time.</summary>
public class DeviceToken
{
    public int Id { get; set; }
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    /// <summary>First characters of the token, so an admin can tell tokens apart without being able to use one.</summary>
    public string Prefix { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>Support trail: what each push did. Trimmed to the latest few hundred per site.</summary>
public class SyncBatchLog
{
    public long Id { get; set; }
    public Guid SiteId { get; set; }
    public DateTime ReceivedAt { get; set; }
    public long ThroughSeq { get; set; }
    public int Changes { get; set; }
    public bool Initial { get; set; }
    public int DurationMs { get; set; }
    /// <summary>applied | rejected | error</summary>
    public string Outcome { get; set; } = "";
    public string? Error { get; set; }
}

/// <summary>"Extended 12 months", "Suspended", "Token rotated": a plain history you can read back when a client calls.</summary>
public class ClientEvent
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public DateTime At { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>
/// A one-time code that lets a till enrol itself: the owner pastes a link containing it, the till redeems it for a
/// device token. Only the hash is stored (the code is shown once, in the portal), it works once, and it expires.
/// </summary>
public class EnrollmentCode
{
    public int Id { get; set; }
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    public string CodeHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// How often a till was heard from in one hour (UTC). It feeds the 24-hour contact strip in the portal, which shows at a glance
/// when a shop's PC was reachable (and so when it lost power or internet). Rows older than a week are removed.
/// </summary>
public class SiteHeartbeat
{
    public int Id { get; set; }
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    /// <summary>Start of the hour, UTC.</summary>
    public DateTime Hour { get; set; }
    public int Contacts { get; set; }
}

/// <summary>
/// One signed-in admin app (a phone or desktop app using /api/admin/v1). Only the token's hash is stored, so a leaked control
/// database cannot be used to sign in. The portal in the browser uses its cookie instead and has no row here.
/// </summary>
public class AdminSession
{
    public int Id { get; set; }
    public int AdminUserId { get; set; }
    public AdminUser AdminUser { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    /// <summary>What the app called itself at sign-in ("Alaa's iPhone"), so a lost device can be told apart and signed out.</summary>
    public string? DeviceName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>
/// What a client bought, as the portal and the admin API name it. There is one subscription, Online (paid months); it covers the cloud
/// copy, the phone app and the online menu. The kinds only say whether the client also runs the POS:
/// <list type="bullet">
/// <item><c>pos</c>: POS only. A licence key, no Online.</item>
/// <item><c>online</c>: POS + Online. A licence key and Online months.</item>
/// <item><c>menu</c>: Online menu only. Online months, no POS, so no branch and no licence key.</item>
/// </list>
/// </summary>
public static class ClientKinds
{
    public const string Pos = "pos", Online = "online", Menu = "menu";

    public static string Of(Client client) => Of(client.HasOnline, client.HasPos);

    public static string Of(bool hasOnline, bool hasPos) => !hasOnline ? Pos : hasPos ? Online : Menu;

    public static string Label(string kind) => kind switch
    {
        Pos => "POS only",
        Menu => "Online menu only",
        _ => "POS + Online",
    };
}
