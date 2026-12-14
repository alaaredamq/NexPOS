using Core.Entities.Base;

namespace Core.Entities.Sales;

/// <summary>
/// One currency of a drawer session, in that currency's own notes. The opening float is written when the drawer opens; the rest when it
/// closes, so a closed day never changes. The session's own columns hold the same shift worked out in the shop's main currency.
/// </summary>
public class CashDrawerCount : BaseEntity, IEntityBase<int>
{
    public int CashDrawerSessionId { get; set; }
    public int CurrencyId { get; set; }

    public decimal Opening { get; set; }

    /// <summary>Cash that came in from sales, less the change given.</summary>
    public decimal? Sales { get; set; }
    public decimal? Drops { get; set; }
    public decimal? Expected { get; set; }
    public decimal? Actual { get; set; }

    public CashDrawerSession CashDrawerSession { get; set; } = null!;
    public Currency Currency { get; set; } = null!;
}
