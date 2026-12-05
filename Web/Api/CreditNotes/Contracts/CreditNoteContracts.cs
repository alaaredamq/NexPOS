using System.ComponentModel.DataAnnotations;

namespace Web.Api.CreditNotes.Contracts;

/// <summary>A return against a sale (credit note). Money is in the receipt's currency.</summary>
public sealed record CreditNoteDto
{
    public required int Id { get; init; }

    /// <summary><c>CN-000001</c>.</summary>
    public required string Number { get; init; }

    public required DateTime Date { get; init; }

    public required int ReceiptId { get; init; }

    public required string ReceiptNumber { get; init; }

    public int? CustomerId { get; init; }

    public string? CustomerName { get; init; }

    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>Given back, VAT included.</summary>
    public required decimal Total { get; init; }

    /// <summary>The VAT inside <see cref="Total"/>.</summary>
    public required decimal TaxAmount { get; init; }

    /// <summary>That VAT in LBP (the same share of the receipt's own LBP VAT).</summary>
    public decimal? TaxAmountLbp { get; init; }

    /// <summary><c>cash</c> (out of the drawer), <c>account</c> (credit on the customer's account), <c>whish</c>, <c>other</c>.</summary>
    public required string RefundMethod { get; init; }

    public required string Reason { get; init; }

    public string? UserName { get; init; }

    /// <summary>The returned lines (empty in a list).</summary>
    public required IReadOnlyList<CreditNoteItemDto> Items { get; init; }
}

public sealed record CreditNoteItemDto
{
    public required int ReceiptItemId { get; init; }

    public required int ProductId { get; init; }

    public required string ProductName { get; init; }

    /// <summary>Pieces, or the weight/volume for a product sold by weight.</summary>
    public required decimal Quantity { get; init; }

    public required decimal Amount { get; init; }

    /// <summary><c>Standard</c>, <c>ZeroRated</c>, <c>Exempt</c>; null on a receipt without VAT.</summary>
    public string? VatTreatment { get; init; }

    public required decimal TaxAmount { get; init; }

    /// <summary>Went back on the shelf.</summary>
    public required bool Restocked { get; init; }
}

/// <summary>A receipt seen for a return: what is left on each line, the returns already made, and whether it can still be voided.</summary>
public sealed record ReceiptReturnsDto
{
    public required int ReceiptId { get; init; }

    public required string ReceiptNumber { get; init; }

    /// <summary>The sale has a customer, so the money can go back on the account.</summary>
    public required bool HasCustomer { get; init; }

    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>Why nothing can be returned: <c>receipt_void</c>, <c>nothing_left</c>; null when something can.</summary>
    public string? ReturnBlocker { get; init; }

    /// <summary>Why the receipt cannot be voided: <c>receipt_void</c>, <c>period_filed</c> (make a return instead), <c>sale_has_returns</c>; null when it can.</summary>
    public string? VoidBlocker { get; init; }

    /// <summary>The last filed day (<c>yyyy-MM-dd</c>) when the sale is in a filed VAT period.</summary>
    public string? FiledThrough { get; init; }

    /// <summary>The user has an open cash drawer to refund cash from.</summary>
    public required bool DrawerOpen { get; init; }

    /// <summary>The shop has a Whish wallet to refund by Whish.</summary>
    public required bool HasWhishWallet { get; init; }

    public required IReadOnlyList<ReturnableLineDto> Lines { get; init; }

    public required IReadOnlyList<CreditNoteDto> CreditNotes { get; init; }
}

public sealed record ReturnableLineDto
{
    public required int ReceiptItemId { get; init; }

    public required int ProductId { get; init; }

    public required string ProductName { get; init; }

    public string? Unit { get; init; }

    /// <summary>Sold by weight or volume: the quantities are that measure (decimals allowed), not pieces.</summary>
    public required bool ByMeasure { get; init; }

    public required decimal Sold { get; init; }

    public required decimal Returned { get; init; }

    public required decimal Left { get; init; }

    /// <summary>What the customer really paid for the line (its share of the receipt's discount taken off), VAT included.</summary>
    public required decimal Paid { get; init; }

    /// <summary>What returning everything left gives back.</summary>
    public required decimal AmountLeft { get; init; }
}

/// <summary>Makes a return dated now.</summary>
public sealed record CreditNoteRequest
{
    [Range(1, int.MaxValue)]
    public required int ReceiptId { get; init; }

    [Required, MinLength(1)]
    public required IReadOnlyList<CreditNoteLineRequest> Lines { get; init; }

    /// <summary><c>cash</c>, <c>account</c>, <c>whish</c>, <c>other</c>.</summary>
    [Required, RegularExpression("(?i)^(cash|account|whish|other)$")]
    public required string RefundMethod { get; init; }

    [Required, StringLength(500)]
    public required string Reason { get; init; }
}

public sealed record CreditNoteLineRequest
{
    [Range(1, int.MaxValue)]
    public required int ReceiptItemId { get; init; }

    /// <summary>Pieces, or the weight/volume for a product sold by weight.</summary>
    [Range(typeof(decimal), "0.001", "1000000")]
    public required decimal Quantity { get; init; }

    /// <summary>Put the units back on the shelf.</summary>
    public bool Restock { get; init; } = true;
}

public sealed record CreditNoteListQuery
{
    /// <summary>Local day, <c>yyyy-MM-dd</c>.</summary>
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    [StringLength(100)]
    public string? Search { get; init; }
}
