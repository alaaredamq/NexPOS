using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Web.Api.Expenses.Contracts;

/// <summary>An expense as the list and the details page show it. Money is in the expense's own currency.</summary>
public sealed record ExpenseDto
{
    public required int Id { get; init; }

    /// <summary><c>EXP-000001</c>.</summary>
    public required string Number { get; init; }

    public required DateTime ExpenseDate { get; init; }

    public required string Category { get; init; }

    public string? Payee { get; init; }

    public string? Reference { get; init; }

    public string? Notes { get; init; }

    public required decimal Amount { get; init; }

    public required int CurrencyId { get; init; }

    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>The VAT inside <see cref="Amount"/> (0 when none).</summary>
    public required decimal VatAmount { get; init; }

    public string? PayeeVatNumber { get; init; }

    /// <summary><c>drawer</c>, <c>whish</c>, <c>bank</c> or <c>other</c>.</summary>
    public required string PaidFrom { get; init; }

    /// <summary><c>recorded</c> or <c>cancelled</c>.</summary>
    public required string Status { get; init; }

    public string? CreatedBy { get; init; }

    public DateTime? CancelledAt { get; init; }

    public string? CancelledBy { get; init; }

    public string? CancelReason { get; init; }
}

/// <summary>The list filter: <c>q</c> matches the category, the payee, the bill number, the notes and <c>EXP-000001</c>.</summary>
public sealed class ExpenseListQuery
{
    [FromQuery(Name = "category")]
    public string? Category { get; set; }

    /// <summary><c>recorded</c> or <c>cancelled</c>; omitted = both.</summary>
    [FromQuery(Name = "status")]
    [RegularExpression("(?i)^(recorded|cancelled)$")]
    public string? Status { get; set; }

    [FromQuery(Name = "from")]
    public DateOnly? From { get; set; }

    [FromQuery(Name = "to")]
    public DateOnly? To { get; set; }
}

/// <summary>Body of a new expense.</summary>
public sealed record ExpenseRequest
{
    /// <summary>The local day it was paid (<c>yyyy-MM-dd</c>); defaults to today.</summary>
    public DateOnly? ExpenseDate { get; init; }

    [Required]
    [StringLength(60)]
    public required string Category { get; init; }

    [StringLength(100)]
    public string? Payee { get; init; }

    [StringLength(100)]
    public string? Reference { get; init; }

    [StringLength(500)]
    public string? Notes { get; init; }

    /// <summary>VAT included; above zero.</summary>
    [Range(0.01, 1_000_000_000_000)]
    public required decimal Amount { get; init; }

    [Range(1, int.MaxValue)]
    public required int CurrencyId { get; init; }

    /// <summary>The VAT inside the amount, from the bill. Ignored unless the shop is VAT-registered.</summary>
    [Range(0, 1_000_000_000_000)]
    public decimal VatAmount { get; init; }

    [StringLength(50)]
    public string? PayeeVatNumber { get; init; }

    /// <summary><c>drawer</c> (a cash drop from the user's open drawer), <c>whish</c> (a withdrawal in the Whish wallet), <c>bank</c> or <c>other</c>.</summary>
    [Required]
    [RegularExpression("(?i)^(drawer|whish|bank|other)$")]
    public required string PaidFrom { get; init; }
}

public sealed record ExpenseCancelRequest
{
    [StringLength(500)]
    public string? Reason { get; init; }
}

public sealed record ExpenseCurrencyTotalDto
{
    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    public required decimal Total { get; init; }

    public required decimal Vat { get; init; }
}

public sealed record ExpenseCategoryTotalDto
{
    public required string Category { get; init; }

    public required string CurrencyNotation { get; init; }

    public required int Count { get; init; }

    public required decimal Total { get; init; }
}

/// <summary>The tiles above the list: recorded expenses per currency and per category, for the same filters (the status filter is ignored).</summary>
public sealed record ExpenseSummaryDto
{
    public required int Count { get; init; }

    public required int CancelledCount { get; init; }

    public required IReadOnlyList<ExpenseCurrencyTotalDto> Totals { get; init; }

    /// <summary>Largest first.</summary>
    public required IReadOnlyList<ExpenseCategoryTotalDto> Categories { get; init; }
}

/// <summary>What the expense form offers.</summary>
public sealed record ExpenseOptionsDto
{
    /// <summary>The usual categories, then the shop's own, most used first.</summary>
    public required IReadOnlyList<string> Categories { get; init; }

    public required IReadOnlyList<ExpenseCurrencyOptionDto> Currencies { get; init; }

    public required int DefaultCurrencyId { get; init; }

    /// <summary>The shop has an active Whish wallet, so "paid by Whish" can take the money out of it.</summary>
    public required bool HasWhishWallet { get; init; }
}

public sealed record ExpenseCurrencyOptionDto
{
    public required int Id { get; init; }

    public required string Code { get; init; }

    public required string Notation { get; init; }
}
