using System.ComponentModel.DataAnnotations;

namespace Web.Api.Vouchers.Contracts;

/// <summary>A receipt voucher (a customer's payment) or a payment voucher (a payment to a supplier).</summary>
public sealed record VoucherDto
{
    public required int Id { get; init; }

    /// <summary><c>RV-000001</c> (receipt voucher) or <c>PV-000001</c> (payment voucher).</summary>
    public required string Number { get; init; }

    /// <summary><c>receipt</c> or <c>payment</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>UTC.</summary>
    public required DateTime Date { get; init; }

    public int? CustomerId { get; init; }

    public int? SupplierId { get; init; }

    /// <summary>The customer's or supplier's name.</summary>
    public required string AccountName { get; init; }

    /// <summary>What was handed over, in <see cref="CurrencyCode"/>.</summary>
    public required decimal Amount { get; init; }

    public required int CurrencyId { get; init; }

    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>What it took off the balance, in the account's currency (the main one for a customer, the supplier's own for a supplier).</summary>
    public required decimal AccountAmount { get; init; }

    public required string AccountNotation { get; init; }

    /// <summary><c>cash</c>, <c>whish</c>, <c>card</c>, <c>bank</c>, <c>cheque</c> or <c>other</c>.</summary>
    public required string Method { get; init; }

    public string? Reference { get; init; }

    public string? Notes { get; init; }

    public required string MadeBy { get; init; }

    public required bool IsCancelled { get; init; }

    public DateTime? CancelledAt { get; init; }

    public string? CancelReason { get; init; }
}

/// <summary>The voucher just recorded and the balance it left.</summary>
public sealed record VoucherSavedDto
{
    public required VoucherDto Voucher { get; init; }

    /// <summary>The account's balance after it, in the account's currency (customer: positive = they still owe; supplier: positive = the shop still owes).</summary>
    public required decimal Balance { get; init; }
}

/// <summary>Body of "collect payment" and "pay supplier".</summary>
public sealed record VoucherRequest
{
    [Range(0.01, 1_000_000_000_000)]
    public required decimal Amount { get; init; }

    /// <summary>The currency of the money handed over (it may differ from the account's: it is converted at today's rate).</summary>
    public required int CurrencyId { get; init; }

    /// <summary><c>cash</c> (through the cash drawer, which must be open), <c>whish</c> (the shop's Whish wallet), <c>card</c>, <c>bank</c>, <c>cheque</c> or <c>other</c>.</summary>
    [Required]
    public required string Method { get; init; }

    /// <summary>Cheque number, transfer or Whish reference.</summary>
    [StringLength(100)]
    public string? Reference { get; init; }

    [StringLength(500)]
    public string? Notes { get; init; }
}

public sealed record VoucherCancelRequest
{
    [Required]
    [StringLength(500, MinimumLength = 3)]
    public required string Reason { get; init; }
}
