using Core.Entities.Base;
using Core.Entities.Users;

namespace Core.Entities.Sales;

/// <summary>How the money of a return goes back to the customer.</summary>
public enum CreditRefundMethod
{
    /// <summary>Cash out of the cash drawer: a cash drop on the refunding user's open session.</summary>
    Cash = 0,

    /// <summary>Taken off what the customer owes (or left as credit on the account): a negative entry in the customer's ledger.</summary>
    Account = 1,

    /// <summary>Sent back by Whish: a withdrawal in the shop's Whish wallet.</summary>
    Whish = 2,

    /// <summary>A card refund, bank transfer or anything else: recorded only.</summary>
    Other = 3,
}

/// <summary>
/// A return against a sale: some or all of its items come back and their money goes back to the customer. It is dated the day it is made,
/// so it lowers the VAT and the sales of that day's period and never changes a period that was already filed. The receipt itself is never
/// changed. A credit note is final: a mistake is put right with a new sale.
/// All money is in the receipt's currency.
/// </summary>
public class CreditNote : BaseEntity, IEntityBase<int>
{
    public int ReceiptId { get; set; }
    public Receipt Receipt { get; set; } = null!;

    /// <summary>The order of the sale, so stock that comes back returns to the batches the sale took it from.</summary>
    public int OrderId { get; set; }

    /// <summary>The receipt's customer (null for a walk-in).</summary>
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    /// <summary>When the return was made (UTC instant).</summary>
    public DateTime CreditDate { get; set; }

    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = null!;

    /// <summary>What goes back to the customer, VAT included.</summary>
    public decimal Total { get; set; }

    /// <summary>The VAT inside <see cref="Total"/>: the output VAT that is given back.</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>
    /// <see cref="TaxAmount"/> in Lebanese pounds: the same share of the receipt's own LBP VAT, so a return takes back exactly what the sale
    /// declared. Null when the receipt had none.
    /// </summary>
    public decimal? TaxAmountLbp { get; set; }

    public CreditRefundMethod RefundMethod { get; set; }

    /// <summary>The cash drop that took the refund out of the drawer (<see cref="CreditRefundMethod.Cash"/>).</summary>
    public int? CashDropId { get; set; }

    /// <summary>The Whish wallet row of the refund (<see cref="CreditRefundMethod.Whish"/>).</summary>
    public int? WalletTransactionId { get; set; }

    /// <summary>The customer's ledger entry of the refund (<see cref="CreditRefundMethod.Account"/>).</summary>
    public int? CustomerDebtTransactionId { get; set; }

    public string Reason { get; set; } = null!;

    /// <summary>Who made it.</summary>
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public ICollection<CreditNoteItem> Items { get; set; } = new List<CreditNoteItem>();

    public string Number => FormatNumber(Id);

    public static string FormatNumber(int id) => $"CN-{id:D6}";
}

/// <summary>One returned line: part or all of one receipt line.</summary>
public class CreditNoteItem : BaseEntity, IEntityBase<int>
{
    public int CreditNoteId { get; set; }
    public CreditNote CreditNote { get; set; } = null!;

    public int ReceiptItemId { get; set; }
    public ReceiptItem ReceiptItem { get; set; } = null!;

    public int ProductId { get; set; }
    public string ProductName { get; set; } = null!;

    /// <summary>
    /// How much came back, in the line's own measure: pieces, or the weight/volume for a product sold by weight
    /// (<see cref="ReceiptItem.WeightOrVolume"/>).
    /// </summary>
    public decimal Quantity { get; set; }

    /// <summary>What goes back for the line, VAT included: its share of what the customer really paid for the receipt line.</summary>
    public decimal Amount { get; set; }

    /// <summary>The line's VAT as sold; null on a receipt without VAT.</summary>
    public Core.Enum.VatTreatment? VatTreatment { get; set; }

    /// <summary>The VAT rate as a fraction, as sold.</summary>
    public decimal TaxRate { get; set; }

    /// <summary>The VAT inside <see cref="Amount"/>, unrounded share of the sold line's VAT rounded to cents.</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>The cost of the units that came back, in the receipt's currency (from the sale's own cost); null when the sale had none.</summary>
    public decimal? Cost { get; set; }

    /// <summary>The units went back on the shelf (false: damaged, thrown away).</summary>
    public bool Restocked { get; set; }
}
