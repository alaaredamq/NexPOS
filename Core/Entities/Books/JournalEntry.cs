namespace Core.Entities.Books;

/// <summary>
/// One entry of the general journal: lines whose debits equal their credits, in the shop's main currency and in Lebanese pounds. Entries are
/// made from the shop's documents (a sale, a return, a purchase, a voucher...) by the posting, once per document and event, or typed by the
/// accountant. An entry is never changed or deleted: a mistake is put right by another entry. Numbered in one series per year (JV-2026-000001).
/// </summary>
public class JournalEntry
{
    public int Id { get; set; }

    /// <summary>The year of <see cref="EntryDate"/> in shop time, and of the numbering series.</summary>
    public int Year { get; set; }
    public int Sequence { get; set; }
    public string Number { get; set; } = null!;

    /// <summary>The day the entry counts on (UTC): the document's own date, or the first open day when that year is already closed.</summary>
    public DateTime EntryDate { get; set; }

    public string Description { get; set; } = null!;

    /// <summary>What made it: <see cref="JournalSources"/>.</summary>
    public string Source { get; set; } = null!;
    /// <summary>The document's id for an entry made from one; null for one typed by hand or a year closing.</summary>
    public int? SourceId { get; set; }
    /// <summary>The document's own number (RCP-..., CN-..., PV-...), to find it from the journal.</summary>
    public string? SourceNumber { get; set; }

    /// <summary>Lebanese pounds for one unit of the main currency used for the LBP columns.</summary>
    public decimal LbpRate { get; set; }

    /// <summary>The document is dated in a year that was already closed, so the entry counts on the first open day instead.</summary>
    public bool IsLate { get; set; }

    /// <summary>For an entry typed by hand: the entry it cancels, when it is a reversal.</summary>
    public int? ReversesId { get; set; }

    /// <summary>Who typed it; null for one the posting made.</summary>
    public int? UserId { get; set; }

    public DateTime PostedAt { get; set; } = DateTime.UtcNow;

    public List<JournalLine> Lines { get; set; } = [];

    public static string FormatNumber(int year, int sequence) => $"JV-{year}-{sequence:D6}";
}

/// <summary>One line of an entry: a debit or a credit on one account, in the main currency and in pounds, with what it was in the document's currency.</summary>
public class JournalLine
{
    public int Id { get; set; }
    public int JournalEntryId { get; set; }
    public JournalEntry JournalEntry { get; set; } = null!;

    public int AccountId { get; set; }
    public LedgerAccount Account { get; set; } = null!;

    /// <summary>In the shop's main currency; one of the two is zero.</summary>
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }

    /// <summary>The same in Lebanese pounds, whole.</summary>
    public decimal DebitLbp { get; set; }
    public decimal CreditLbp { get; set; }

    /// <summary>The document's currency and the line's amount in it (positive for a debit), when that is not the main currency.</summary>
    public int? CurrencyId { get; set; }
    public decimal? CurrencyAmount { get; set; }

    public string? Memo { get; set; }

    /// <summary>The customer or supplier of a line on their control account (411 / 401), for their statements.</summary>
    public int? CustomerId { get; set; }
    public int? SupplierId { get; set; }
}

/// <summary>A year whose books are closed: its income and expenses were moved to the year's result, and nothing dated in it may change.</summary>
public class FinancialYear
{
    public int Id { get; set; }
    public int Year { get; set; }
    public DateTime ClosedAt { get; set; }
    public int ClosedByUserId { get; set; }
    public int ClosingEntryId { get; set; }
    public decimal Result { get; set; }

    /// <summary>Set when the year was opened again; its closing entry is reversed and another close makes a new row.</summary>
    public DateTime? ReopenedAt { get; set; }
    public int? ReopenedByUserId { get; set; }
    public string? ReopenReason { get; set; }
}

/// <summary>What made a journal entry. A document's entry is found again by (source, document id): one entry each.</summary>
public static class JournalSources
{
    public const string Sale = "Sale";
    public const string SaleVoid = "SaleVoid";
    public const string Return = "Return";
    public const string Purchase = "Purchase";
    public const string PurchaseCancel = "PurchaseCancel";
    public const string Expense = "Expense";
    public const string ExpenseCancel = "ExpenseCancel";
    public const string Voucher = "Voucher";
    public const string VoucherCancel = "VoucherCancel";
    public const string CustomerCorrection = "CustomerCorrection";
    public const string SupplierCorrection = "SupplierCorrection";
    public const string CashDrop = "CashDrop";
    public const string DrawerCount = "DrawerCount";
    public const string Wallet = "Wallet";
    public const string Donation = "Donation";
    public const string DonationCancel = "DonationCancel";
    public const string Manual = "Manual";
    public const string YearClose = "YearClose";
    public const string YearReopen = "YearReopen";
}
