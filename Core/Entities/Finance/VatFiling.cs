using Core.Entities.Base;
using Core.Entities.Users;

namespace Core.Entities.Finance;

/// <summary>
/// A VAT return the shop has filed with the Ministry of Finance. Everything dated up to the last filed day is locked: a sale in it can no
/// longer be voided (a return is made instead, dated today), and no purchase or expense can be added to it or cancelled in it, so the
/// figures that were declared never change. Only the latest filing can be reopened, and reopening is kept (never deleted).
/// </summary>
public class VatFiling : BaseEntity, IEntityBase<int>
{
    /// <summary>First local day of the period.</summary>
    public DateTime PeriodFrom { get; set; }

    /// <summary>Last local day of the period: everything up to the end of this day is locked.</summary>
    public DateTime PeriodTo { get; set; }

    /// <summary>VAT collected on sales less VAT given back on returns, in LBP, as the report showed it when filed.</summary>
    public decimal OutputVatLbp { get; set; }

    /// <summary>VAT paid on purchases and expenses, in LBP, as filed.</summary>
    public decimal InputVatLbp { get; set; }

    /// <summary>
    /// Credit carried over from the previous period (box 310 of the Ministry's form), LBP: the previous filing's credit unless the owner
    /// typed another figure (the first filing in the app, or a credit the Ministry refunded or set by notice).
    /// </summary>
    public decimal CarriedInLbp { get; set; }

    /// <summary>The Ministry's receipt or declaration number, to match the paper.</summary>
    public string? Reference { get; set; }

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>Set when it was reopened: it no longer locks anything, and a new filing can cover the period again.</summary>
    public DateTime? ReopenedAt { get; set; }
    public int? ReopenedByUserId { get; set; }
    public string? ReopenReason { get; set; }

    /// <summary>Output less the carried-over credit less input. Positive: VAT to pay (box 340). Negative: credit carried to the next period (box 350).</summary>
    public decimal VatDueLbp => OutputVatLbp - CarriedInLbp - InputVatLbp;

    /// <summary>The credit this period hands to the next one (box 350); 0 when VAT is due.</summary>
    public decimal CarriedOutLbp => VatDueLbp < 0 ? -VatDueLbp : 0;
}
