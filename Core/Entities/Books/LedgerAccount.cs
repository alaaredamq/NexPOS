namespace Core.Entities.Books;

/// <summary>What an account is, for the trial balance and the year end: classes 1 to 5 are carried into the next year, 6 and 7 are closed.</summary>
public enum AccountKind
{
    Asset = 0,
    Liability = 1,
    Equity = 2,
    Income = 3,
    Expense = 4,
}

/// <summary>
/// One account of the chart of accounts, after the Lebanese general chart (Decree 4665/1983: class 1 equity, 2 fixed assets, 3 stock, 4 third
/// parties, 5 cash and banks, 6 expenses, 7 income). The app's own accounts carry a <see cref="Role"/> it finds them by, so the accountant can
/// renumber or rename them without breaking the posting.
/// </summary>
public class LedgerAccount
{
    public int Id { get; set; }

    /// <summary>The account number, e.g. 531. Unique.</summary>
    public string Code { get; set; } = null!;

    public string NameEn { get; set; } = null!;
    public string NameAr { get; set; } = null!;

    /// <summary>1 to 7, the first digit of the Lebanese chart.</summary>
    public int Class { get; set; }

    public AccountKind Kind { get; set; }

    /// <summary>What the app posts to it ("cash", "sales", "expense:Rent"); null for an account the accountant added.</summary>
    public string? Role { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
