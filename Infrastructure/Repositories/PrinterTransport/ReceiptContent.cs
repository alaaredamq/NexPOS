using System.Globalization;
using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.Printing;
using Core.Time;
using Core.Vat;

namespace Infrastructure.Repositories.PrinterTransport;

internal sealed record ReceiptRow(string Label, string Value);

internal sealed record ReceiptLine(string Name, string Quantity, string UnitPrice, string Total, string? Discount, bool SinglePiece);

/// <summary>
/// What a receipt says, as finished text and free of any layout, so the styles in <see cref="ReceiptLayouts"/> can only differ in how it
/// looks: no style can leave out a VAT line or a payment another one prints. Labels carry no colon; a style adds one when it wants it.
/// </summary>
internal sealed record ReceiptContent
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Null when the shop has no store settings at all.</summary>
    public string? StoreName { get; private init; }
    public IReadOnlyList<string> Address { get; private init; } = [];
    public string? Phone { get; private init; }
    public ReceiptRow? TaxNumber { get; private init; }

    public required string Number { get; init; }
    /// <summary>The sale's number as the Orders page shows it (ORD-000042). Null when there is no order, or when <see cref="Number"/> already is it.</summary>
    public ReceiptRow? Order { get; private init; }
    public required string Date { get; init; }
    /// <summary>Customer and cashier, the ones that are known.</summary>
    public IReadOnlyList<ReceiptRow> People { get; private init; } = [];

    public IReadOnlyList<ReceiptLine> Items { get; private init; } = [];

    /// <summary>Subtotal, discount, tax from before VAT, cash rounding.</summary>
    public IReadOnlyList<ReceiptRow> Sums { get; private init; } = [];
    public required string Total { get; init; }

    /// <summary>
    /// The VAT inside the total (for a registered shop), then the total in Lebanese pounds and the rate it was worked out at, for a sale
    /// in another currency: the law asks a dollar invoice to show both. Empty when neither applies.
    /// </summary>
    public IReadOnlyList<ReceiptRow> Vat { get; private init; } = [];
    public IReadOnlyList<string> VatNotes { get; private init; } = [];

    public IReadOnlyList<ReceiptRow> Payments { get; private init; } = [];

    public string? Thanks { get; private init; }
    public IReadOnlyList<string> Footer { get; private init; } = [];

    /// <summary>Every name and number row above the items, the receipt number first.</summary>
    public IReadOnlyList<ReceiptRow> Meta => [new("Receipt #", Number), .. Order is null ? [] : new[] { Order }, new("Date", Date), .. People];

    public static ReceiptContent Of(Receipt receipt, StoreSettings? store)
    {
        var notation = receipt.Currency?.Notation ?? "";
        string Money(decimal amount) => $"{notation}{amount.ToString("F2", Inv)}";
        static IReadOnlyList<string> Filled(params string?[] lines) => lines.Where(l => !string.IsNullOrEmpty(l)).Select(l => l!).ToList();

        var vat = ReceiptVat.Of(receipt);
        var order = $"ORD-{receipt.OrderId:D6}";

        return new ReceiptContent
        {
            StoreName = store?.StoreName,
            Address = Filled(store?.AddressLine1, store?.AddressLine2),
            Phone = string.IsNullOrEmpty(store?.Phone) ? null : store.Phone,
            TaxNumber = string.IsNullOrEmpty(store?.TaxId) ? null : new(receipt.TaxIncluded ? "VAT No" : "Tax ID", store.TaxId),
            Number = receipt.ReceiptNumber,
            Order = receipt.OrderId <= 0 || receipt.ReceiptNumber == order ? null : new("Order #", order),
            Date = receipt.ReceiptDate.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv),
            People = PeopleOf(receipt),
            Items = receipt.ReceiptItems.Select(item =>
            {
                // A zero-rated or exempt line carries its letter, explained under the VAT lines.
                var mark = vat is null ? null : ReceiptVat.Mark(item.VatTreatment);
                var hasUnit = !string.IsNullOrEmpty(item.Unit) && !item.Unit.Equals("piece", StringComparison.OrdinalIgnoreCase);
                var quantity = item.Quantity.ToString("0.###", Inv);
                return new ReceiptLine(
                    mark is null ? item.ProductName : $"{item.ProductName} ({mark})",
                    hasUnit ? $"{quantity} {item.Unit}" : quantity,
                    Money(item.UnitPrice),
                    Money(item.LineTotal),
                    item.DiscountAmount > 0 ? $"-{Money(item.DiscountAmount)}" : null,
                    SinglePiece: item.Quantity == 1 && !hasUnit);
            }).ToList(),
            Sums = SumsOf(receipt, vat, Money),
            Total = Money(receipt.TotalAmount),
            Vat = [.. vat is null ? [] : VatRows(receipt, vat, Money), .. LbpRows(receipt)],
            VatNotes = vat is null ? [] : Filled(
                string.Join(", ", Filled(vat.HasZeroRated ? "Z = zero-rated" : null, vat.HasExempt ? "E = no VAT" : null)),
                "Prices include VAT"),
            Payments = PaymentsOf(receipt, Money),
            Thanks = store is null ? "Thank you!" : store.ReceiptFooterMessage is { Length: > 0 } thanks ? thanks : null,
            Footer = Filled(store?.FooterLine1, store?.FooterLine2, store?.FooterLine3),
        };
    }

    private static List<ReceiptRow> PeopleOf(Receipt receipt)
    {
        var people = new List<ReceiptRow>();
        var customer = !string.IsNullOrWhiteSpace(receipt.CustomerName)
            ? receipt.CustomerName.Trim()
            : $"{receipt.Customer?.FirstName} {receipt.Customer?.LastName}".Trim();
        if (customer.Length > 0) people.Add(new("Customer", customer));

        if (receipt.Cashier != null)
        {
            var cashier = $"{receipt.Cashier.FirstName} {receipt.Cashier.LastName}".Trim();
            people.Add(new("Cashier", cashier.Length == 0 ? receipt.Cashier.Username : cashier));
        }
        return people;
    }

    private static List<ReceiptRow> SumsOf(Receipt receipt, ReceiptVat? vat, Func<decimal, string> money)
    {
        var sums = new List<ReceiptRow> { new("Subtotal", money(receipt.SubTotal)) };
        // Both forms, whichever way the cashier entered it: "Discount (10%):  -$5.00"
        if (receipt.DiscountAmount > 0)
            sums.Add(new($"Discount ({receipt.GetDiscount().PercentageText})", $"-{money(receipt.DiscountAmount)}"));
        // VAT inside the prices is shown under the total, never added to it; tax from before VAT was added on top.
        if (vat is null && receipt.TaxAmount > 0)
            sums.Add(new("Tax", money(receipt.TaxAmount)));
        var adjustment = receipt.GetAdjustment();
        if (adjustment != 0)
            sums.Add(new(adjustment > 0 ? "Surcharge" : "Adjustment", $"{(adjustment > 0 ? "+" : "-")}{money(Math.Abs(adjustment))}"));
        return sums;
    }

    private static List<ReceiptRow> VatRows(Receipt receipt, ReceiptVat vat, Func<decimal, string> money)
    {
        var rows = new List<ReceiptRow>
        {
            new("Total excl. VAT", money(vat.TotalExcludingVat)),
            new(vat.RatePercent is null ? "VAT" : $"VAT {vat.RateText}", money(vat.Vat)),
        };
        if (vat.VatLbp is { } lbp && receipt.Currency?.Code != "LBP")
            rows.Add(new("VAT in LBP", $"{lbp.ToString("N0", Inv)} LBP"));
        return rows;
    }

    /// <summary>"Total in LBP" and "Rate" for a sale in another currency whose pound rate was saved; nothing otherwise.</summary>
    internal static List<ReceiptRow> LbpRows(Receipt receipt)
    {
        if (receipt.Currency is not { } currency || currency.Code == "LBP" || receipt.LbpRate is not (> 0 and var rate)) return [];
        var total = Math.Round(receipt.TotalAmount * rate, 0, MidpointRounding.AwayFromZero);
        return [new("Total in LBP", $"{total.ToString("N0", Inv)} LBP"), new("Rate", $"1 {currency.Code} = {rate.ToString("#,##0.##", Inv)} LBP")];
    }

    private static List<ReceiptRow> PaymentsOf(Receipt receipt, Func<decimal, string> money)
    {
        var rows = new List<ReceiptRow>();
        // Settled more than one way (part paid now, the rest on the customer's account): one row per way, e.g. "Cash: 30.00" and
        // "Customer Debt: 70.00", instead of one method and "Paid".
        var payments = receipt.ReceiptPayments?.Where(p => !p.IsDeleted).ToList() ?? [];
        var split = payments.Count > 1;
        if (split)
            rows.AddRange(payments.Select(p => new ReceiptRow(p.PaymentMethod?.Name ?? "Payment", money(p.Amount))));
        else if (!string.IsNullOrEmpty(receipt.PaymentMethod?.Name))
            rows.Add(new("Payment", receipt.PaymentMethod.Name));

        // The provider's own number (a Whish transfer) when the cashier typed one. "TXN-..." is the till's internal id, not worth printing.
        var reference = receipt.ReceiptPayments?
            .Select(p => p.ReferenceNumber)
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r) && !r.StartsWith("TXN-", StringComparison.Ordinal));
        if (reference != null) rows.Add(new("Ref", reference));
        // The notes themselves, when they say more than the amount paid: a second currency, or change given back.
        if (receipt.Cash.Any(c => c.ChangeGiven > 0 || c.CurrencyId != receipt.CurrencyId))
        {
            string Notes(ReceiptCash cash, decimal amount) => cash.CurrencyId == receipt.CurrencyId ? money(amount) : CashText.Money(amount, cash.Currency);
            var notes = receipt.Cash.OrderByDescending(c => c.CurrencyId == receipt.CurrencyId).ThenBy(c => c.CurrencyId).ToList();
            rows.AddRange(notes.Where(c => c.Received > 0).Select(c => new ReceiptRow("Paid", Notes(c, c.Received))));
            rows.AddRange(notes.Where(c => c.ChangeGiven > 0).Select(c => new ReceiptRow("Change", Notes(c, c.ChangeGiven))));
            return rows;
        }
        if (receipt.AmountPaid > 0 && !split) rows.Add(new("Paid", money(receipt.AmountPaid)));
        if (receipt.ChangeAmount > 0) rows.Add(new("Change", money(receipt.ChangeAmount)));
        return rows;
    }
}
