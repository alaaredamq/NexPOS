namespace Web.Api.Statements.Contracts;

/// <summary>Whose statement: a customer's (what they owe the shop) or a supplier's (what the shop owes them).</summary>
public enum StatementParty
{
    Customer,
    Supplier,
}

/// <summary>
/// A statement of account for a period: the balance at its start, every movement with the balance after it, and the balance at its end.
/// Positive balances mean the customer owes the shop / the shop owes the supplier. Money is in <see cref="CurrencyNotation"/>: the shop's
/// default currency for a customer, the supplier's own currency for a supplier.
/// </summary>
public sealed record StatementDto
{
    public required int PartyId { get; init; }

    public required string Name { get; init; }

    public string? Phone { get; init; }

    public string? Address { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>First day, <c>yyyy-MM-dd</c>; null = from the very first entry.</summary>
    public string? From { get; init; }

    /// <summary>Last day, <c>yyyy-MM-dd</c>, included.</summary>
    public required string To { get; init; }

    /// <summary>The balance at the start of <see cref="From"/> (with no <see cref="From"/>: only what the ledger cannot explain, such as a
    /// balance entered before the ledger existed).</summary>
    public required decimal OpeningBalance { get; init; }

    /// <summary>Oldest first.</summary>
    public required IReadOnlyList<StatementEntryDto> Entries { get; init; }

    /// <summary>Sum of the movements that added to the balance (charged / bought).</summary>
    public required decimal Increases { get; init; }

    /// <summary>Sum of the movements that took off the balance (paid, cancelled), as a positive number.</summary>
    public required decimal Decreases { get; init; }

    public required decimal ClosingBalance { get; init; }

    /// <summary>The account's balance today (equals <see cref="ClosingBalance"/> when the period ends today).</summary>
    public required decimal BalanceNow { get; init; }
}

public sealed record StatementEntryDto
{
    public required int Id { get; init; }

    /// <summary>When it was recorded (UTC).</summary>
    public required DateTime Date { get; init; }

    /// <summary>Customers: <c>Sale</c>, <c>Payment</c>, <c>ManualAdjustment</c>, <c>SaleReversal</c>, <c>SaleTransfer</c>, <c>SaleReturn</c>. Suppliers:
    /// <c>Purchase</c>, <c>Payment</c>, <c>ManualAdjustment</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The receipt number of the sale (customer lines that belong to a sale).</summary>
    public string? Reference { get; init; }

    public string? Note { get; init; }

    public int? OrderId { get; init; }

    /// <summary>Signed: positive adds to the balance, negative takes off it.</summary>
    public required decimal Amount { get; init; }

    /// <summary>The balance after this line.</summary>
    public required decimal Balance { get; init; }
}

/// <summary>Answer of the print endpoint: the printer being unavailable is an answer, not an error.</summary>
public sealed record StatementPrintResultDto
{
    public required bool Printed { get; init; }

    public required string Message { get; init; }
}
