using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Vat;

/// <summary>
/// Something would change a VAT period that was already filed (a void, a back-dated purchase or expense, a cancel). The API answers
/// 409 <c>period_filed</c>. Not an <see cref="InvalidOperationException"/> on purpose: callers that turn those into "already void" must
/// not swallow it.
/// </summary>
public sealed class FiledPeriodException(DateTime filedThrough, string what) : Exception($"{what} is in a VAT period filed through {filedThrough:yyyy-MM-dd}.")
{
    public const string Code = "period_filed";

    /// <summary>The last filed local day.</summary>
    public DateTime FiledThrough { get; } = filedThrough;
}

/// <summary>Up to which day the books are locked by a filed VAT return (<see cref="Core.Entities.Finance.VatFiling"/>).</summary>
public static class FiledPeriod
{
    /// <summary>The last local day of the latest filing still in force; null when nothing was filed (or all were reopened).</summary>
    public static async Task<DateTime?> ThroughAsync(ErpDbContext db)
        => await db.VatFilings.AsNoTracking().Where(f => f.ReopenedAt == null).OrderByDescending(f => f.PeriodTo)
            .Select(f => (DateTime?)f.PeriodTo).FirstOrDefaultAsync();

    /// <summary>True when the UTC instant falls on or before the last filed day.</summary>
    public static bool Covers(DateTime? filedThrough, DateTime utc)
        => filedThrough is { } through && utc.UtcToLocal().Date <= through.Date;

    /// <summary>Throws <see cref="FiledPeriodException"/> when the local day <paramref name="localDay"/> is inside a filed period.</summary>
    public static async Task EnsureDayOpenAsync(ErpDbContext db, DateTime localDay, string what)
    {
        var through = await ThroughAsync(db);
        if (through is { } last && localDay.Date <= last.Date)
            throw new FiledPeriodException(last, what);
    }

    /// <summary>Throws <see cref="FiledPeriodException"/> when <paramref name="utc"/> is inside a filed period.</summary>
    /// <param name="what">For the log ("Receipt R-...").</param>
    public static async Task EnsureOpenAsync(ErpDbContext db, DateTime utc, string what)
    {
        var through = await ThroughAsync(db);
        if (Covers(through, utc))
            throw new FiledPeriodException(through!.Value, what);
    }
}
