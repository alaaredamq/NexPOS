using Cloud.Data;

namespace Cloud.Services;

public enum SubscriptionState { None, Active, Grace, Expired, Suspended }

/// <summary>
/// Mirrors the till's own licensing philosophy: warn first, never cut anyone off abruptly, never touch their data.
/// After expiry the mirror keeps accepting data for a grace week, then pushes are refused (HTTP 402) and the
/// till simply queues its changes. Selling at the till is not affected at any point.
/// </summary>
public static class SubscriptionRules
{
    public const int GraceDays = 7;

    public static SubscriptionState Evaluate(Subscription? subscription, DateTime nowUtc)
    {
        if (subscription is null) return SubscriptionState.None;
        if (subscription.IsSuspended) return SubscriptionState.Suspended;
        if (nowUtc <= subscription.ExpiresAt) return SubscriptionState.Active;
        return nowUtc <= subscription.ExpiresAt.AddDays(GraceDays) ? SubscriptionState.Grace : SubscriptionState.Expired;
    }

    public static bool AllowsSync(SubscriptionState state) => state is SubscriptionState.Active or SubscriptionState.Grace;

    /// <summary>
    /// Whether the client's public online menu answers. The menu is part of Online, so it needs paid time like the rest: it stays up through
    /// the grace week, then goes offline until months are added (nothing is deleted, and the owner can still edit it). A client switched off
    /// in the portal has no menu either. Needs <see cref="Client.Subscription"/> loaded.
    /// </summary>
    public static bool MenuIsLive(Client client, DateTime nowUtc) => client.IsActive && AllowsSync(Evaluate(client.Subscription, nowUtc));

    /// <summary>Renewing early keeps the remaining time; renewing late starts from today, so nobody is charged for a gap.</summary>
    public static DateTime ExtendedExpiry(Subscription subscription, int months, DateTime nowUtc)
        => (subscription.ExpiresAt > nowUtc ? subscription.ExpiresAt : nowUtc).AddMonths(months);

    /// <summary>
    /// When an end date picked as a day runs out: the last second of that day in the provider's time zone, as UTC. So "ends 2027-03-15"
    /// means the whole of the 15th is paid for, and the portal shows the same day back. 23:59:59 is used rather than the next midnight
    /// because some zones (Beirut among them) move their clocks at midnight, when that midnight does not exist.
    /// </summary>
    public static DateTime EndOfDay(DateOnly day, TimeZoneInfo zone)
    {
        var last = day.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(last)) last = last.AddHours(-1);
        return TimeZoneInfo.ConvertTimeToUtc(last, zone);
    }
}

public enum SyncHealth { Never, Ok, Stale, Down }

public static class SyncHealthRules
{
    public static SyncHealth Classify(DateTime? lastSyncUtc, DateTime nowUtc)
    {
        if (lastSyncUtc is null) return SyncHealth.Never;
        var age = nowUtc - lastSyncUtc.Value;
        // A connected till checks in at least every 10 minutes even when the shop is quiet, so 25 minutes of silence is a real signal.
        if (age <= TimeSpan.FromMinutes(25)) return SyncHealth.Ok;
        return age <= TimeSpan.FromHours(24) ? SyncHealth.Stale : SyncHealth.Down;
    }
}
