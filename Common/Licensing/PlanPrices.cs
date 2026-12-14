namespace Common.Licensing;

/// <summary>
/// The yearly prices, in US dollars, for the tools that issue keys (Coduo Studio and the console). Agreed with the owner on
/// 2026-12-14 (docs/online/BRANCHES-PLAN.md). The landing page (Cloud/wwwroot/home/index.html) has its own copy: change both.
/// Coduo POS itself never shows a price.
/// </summary>
public static class PlanPrices
{
    public const string Currency = "USD";

    /// <summary>Each PC beyond the first in a branch, on either plan.</summary>
    public const decimal ExtraPc = 20m;

    /// <summary>Coduo Cloud for one branch, on top of its licence.</summary>
    public const decimal OnlinePerBranch = 60m;

    /// <summary>A branch with one PC. A client's first branch pays the full price, each further one less.</summary>
    public static decimal Branch(LicensePlan plan, bool furtherBranch) => plan switch
    {
        LicensePlan.Basic => furtherBranch ? 150m : 180m,
        _ => furtherBranch ? 200m : 240m,
    };

    /// <summary>A branch's licence for a year: the branch price plus its extra PCs. Online is not in it.</summary>
    public static decimal Licence(LicensePlan plan, int pcs, bool furtherBranch)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pcs, 1);
        return Branch(plan, furtherBranch) + (pcs - 1) * ExtraPc;
    }
}
