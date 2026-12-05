using Core.Auditing;
using Core.Entities.Finance;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Reports;

/// <summary>A broken rule of filing or reopening a VAT period; <see cref="Code"/> goes to the API as is.</summary>
public sealed class VatFilingRuleException(string code, string message) : Exception(message)
{
    public const string BadPeriod = "bad_period";
    public const string PeriodNotOver = "period_not_over";
    public const string OverlapsFiled = "overlaps_filed";
    public const string NotLatest = "not_latest";
    public const string AlreadyReopened = "already_reopened";
    public const string ReasonRequired = "reason_required";
    public const string BadCredit = "bad_credit";

    public string Code { get; } = code;
}

public interface IVatFilingService
{
    /// <summary>Every filing, the latest period first, reopened ones included.</summary>
    Task<List<VatFiling>> ListAsync();

    /// <summary>
    /// Marks the local days <paramref name="fromDay"/> to <paramref name="toDay"/> as filed, keeping the report's figures of that moment.
    /// The period must be over (it ends before today) and start after the last period still filed. <paramref name="carriedInLbp"/> is
    /// the credit carried over from before (box 310); null takes the credit the last filing still in force handed on.
    /// </summary>
    Task<VatFiling> FileAsync(DateTime fromDay, DateTime toDay, string? reference, decimal? carriedInLbp, int userId);

    /// <summary>The credit the last filing in force before <paramref name="fromDay"/> hands on (its box 350), with that filing; 0 and null when none.</summary>
    Task<(decimal CarriedIn, VatFiling? From)> CarriedInAsync(DateTime fromDay);

    /// <summary>Reopens the latest filing still in force (to correct something before filing again); null when it does not exist.</summary>
    Task<VatFiling?> ReopenAsync(int id, int userId, string? reason);
}

public sealed class VatFilingService(ErpDbContext db, IVatReturnService vat, IAuditTrail audit) : IVatFilingService
{
    public async Task<List<VatFiling>> ListAsync()
        => await db.VatFilings.AsNoTracking().Include(f => f.User)
            .OrderByDescending(f => f.PeriodTo).ThenByDescending(f => f.Id).ToListAsync();

    public async Task<(decimal CarriedIn, VatFiling? From)> CarriedInAsync(DateTime fromDay)
    {
        var previous = await db.VatFilings.AsNoTracking()
            .Where(f => f.ReopenedAt == null && f.PeriodTo < fromDay.Date)
            .OrderByDescending(f => f.PeriodTo).FirstOrDefaultAsync();
        return (previous?.CarriedOutLbp ?? 0, previous);
    }

    public async Task<VatFiling> FileAsync(DateTime fromDay, DateTime toDay, string? reference, decimal? carriedInLbp, int userId)
    {
        fromDay = fromDay.Date;
        toDay = toDay.Date;
        if (fromDay > toDay)
            throw new VatFilingRuleException(VatFilingRuleException.BadPeriod, "The period ends before it starts.");
        // Today is still selling: a period is filed once it is over, so nothing new can land in it.
        if (toDay >= DateTime.Now.Date)
            throw new VatFilingRuleException(VatFilingRuleException.PeriodNotOver, "A period can be filed once it is over (it must end before today).");

        var through = await Application.Services.Vat.FiledPeriod.ThroughAsync(db);
        if (through is { } last && fromDay <= last.Date)
            throw new VatFilingRuleException(VatFilingRuleException.OverlapsFiled, $"The days up to {last:yyyy-MM-dd} are already filed.");

        if (carriedInLbp is < 0)
            throw new VatFilingRuleException(VatFilingRuleException.BadCredit, "The credit carried over cannot be negative.");
        var carriedIn = carriedInLbp is { } typed ? Math.Round(typed, 0, MidpointRounding.AwayFromZero) : (await CarriedInAsync(fromDay)).CarriedIn;

        var (fromUtc, toUtc) = AppTime.LocalDayRangeToUtc(fromDay, toDay);
        var figures = await vat.BuildAsync(fromUtc, toUtc);

        var filing = new VatFiling
        {
            PeriodFrom = fromDay,
            PeriodTo = toDay,
            OutputVatLbp = figures.OutputVatLbp,
            InputVatLbp = figures.InputVatLbp,
            CarriedInLbp = carriedIn,
            Reference = Clean(reference, 100),
            UserId = userId,
        };
        db.VatFilings.Add(filing);
        await db.SaveChangesAsync();

        audit.LogBusiness(AuditActions.VatPeriodFiled,
            $"VAT period {fromDay:yyyy-MM-dd} to {toDay:yyyy-MM-dd} filed: output {filing.OutputVatLbp:0} LBP, credit carried in {filing.CarriedInLbp:0} LBP, input {filing.InputVatLbp:0} LBP, due {filing.VatDueLbp:0} LBP",
            nameof(VatFiling), entityId: filing.Id, entityLabel: $"{fromDay:yyyy-MM-dd}..{toDay:yyyy-MM-dd}",
            details: new { filing.Id, filing.PeriodFrom, filing.PeriodTo, filing.OutputVatLbp, filing.InputVatLbp, filing.CarriedInLbp, filing.Reference });
        return (await db.VatFilings.AsNoTracking().Include(f => f.User).FirstAsync(f => f.Id == filing.Id));
    }

    public async Task<VatFiling?> ReopenAsync(int id, int userId, string? reason)
    {
        var filing = await db.VatFilings.FirstOrDefaultAsync(f => f.Id == id);
        if (filing is null) return null;
        if (filing.ReopenedAt is not null)
            throw new VatFilingRuleException(VatFilingRuleException.AlreadyReopened, "That filing was already reopened.");
        var cleanReason = Clean(reason, 500) ?? throw new VatFilingRuleException(VatFilingRuleException.ReasonRequired, "Say why the period is reopened.");

        // Only the latest: reopening an older one would unlock days under a later filing.
        var latest = await db.VatFilings.Where(f => f.ReopenedAt == null).OrderByDescending(f => f.PeriodTo).Select(f => f.Id).FirstAsync();
        if (latest != filing.Id)
            throw new VatFilingRuleException(VatFilingRuleException.NotLatest, "Only the latest filed period can be reopened.");

        filing.ReopenedAt = DateTime.UtcNow;
        filing.ReopenedByUserId = userId;
        filing.ReopenReason = cleanReason;
        filing.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        audit.LogBusiness(AuditActions.VatPeriodReopened,
            $"VAT period {filing.PeriodFrom:yyyy-MM-dd} to {filing.PeriodTo:yyyy-MM-dd} reopened: {cleanReason}",
            nameof(VatFiling), entityId: filing.Id, entityLabel: $"{filing.PeriodFrom:yyyy-MM-dd}..{filing.PeriodTo:yyyy-MM-dd}",
            details: new { filing.Id, cleanReason });
        return await db.VatFilings.AsNoTracking().Include(f => f.User).FirstAsync(f => f.Id == filing.Id);
    }

    private static string? Clean(string? text, int max)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }
}
