using Core.Entities.Base;
using Core.Entities.Sales;
using Core.Entities.Users;

namespace Core.Entities.Finance;

/// <summary>Where the money for an expense came from.</summary>
public enum ExpensePaidFrom
{
    /// <summary>Cash out of the cash drawer: a cash drop on the paying user's open session.</summary>
    Drawer = 0,

    /// <summary>The shop's Whish account: a withdrawal in the Whish wallet.</summary>
    Whish = 1,

    /// <summary>A bank transfer, card or cheque: recorded only.</summary>
    Bank = 2,

    /// <summary>Anything else (the owner's own pocket ...): recorded only.</summary>
    Other = 3,
}

public enum ExpenseStatus
{
    Recorded = 0,

    /// <summary>Taken back (entered by mistake). The cash drop or wallet row stays: the money did leave.</summary>
    Cancelled = 1,
}

/// <summary>
/// A running cost of the shop - rent, salaries, the generator, internet - that is not stock (stock is a purchase). It counts in profit
/// and loss, and the VAT on its invoice counts as VAT paid in the VAT return. All money is in the expense's own currency.
/// </summary>
public class Expense : BaseEntity, IEntityBase<int>
{
    /// <summary>The day it was paid (UTC instant; shown as a local day).</summary>
    public DateTime ExpenseDate { get; set; }

    /// <summary>Free text grouped by its spelling ("Rent", "Salaries"); the form suggests the usual ones and those used before.</summary>
    public string Category { get; set; } = null!;

    /// <summary>Who was paid (the landlord, the generator owner ...).</summary>
    public string? Payee { get; set; }

    /// <summary>The number on the bill or invoice, to match the paper.</summary>
    public string? Reference { get; set; }

    public string? Notes { get; set; }

    /// <summary>What was paid, VAT included.</summary>
    public decimal Amount { get; set; }

    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = null!;

    /// <summary>The VAT inside <see cref="Amount"/>, from the bill (0 when none). Only a VAT-registered shop records it.</summary>
    public decimal VatAmount { get; set; }

    /// <summary><see cref="VatAmount"/> in Lebanese pounds at the rate of the day it was entered; null when none or no LBP currency.</summary>
    public decimal? VatAmountLbp { get; set; }

    /// <summary>Lebanese pounds for one unit of the expense's currency on the day it was entered, for the VAT return's amounts in LBP; null when unknown.</summary>
    public decimal? LbpRate { get; set; }

    /// <summary>The VAT number on the bill, so the VAT can be claimed back.</summary>
    public string? PayeeVatNumber { get; set; }

    public ExpensePaidFrom PaidFrom { get; set; }

    /// <summary>The cash drop that took the money out of the drawer (<see cref="ExpensePaidFrom.Drawer"/>).</summary>
    public int? CashDropId { get; set; }

    /// <summary>The Whish wallet row of the payment (<see cref="ExpensePaidFrom.Whish"/>).</summary>
    public int? WalletTransactionId { get; set; }

    /// <summary>Who entered it.</summary>
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public ExpenseStatus Status { get; set; } = ExpenseStatus.Recorded;
    public DateTime? CancelledAt { get; set; }
    public int? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }

    public string Number => FormatNumber(Id);

    public static string FormatNumber(int id) => $"EXP-{id:D6}";
}
