using System.Globalization;
using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.Enum;
using Core.Time;
using Core.Vat;

namespace Core.Printing;

/// <summary>A label and its value. <paramref name="Strong"/> rows are the ones to look for (the total).</summary>
public sealed record InvoiceRow(string Label, string Value, bool Strong = false)
{
    /// <summary>The label in Arabic, printed under the English one: Lebanese invoices are read in both.</summary>
    public string? Arabic { get; init; }
}

/// <param name="Code">The barcode, null when the product has none.</param>
/// <param name="Vat">The line's VAT as it was sold ("11%", "0%", "Exempt"); null on an invoice without VAT.</param>
public sealed record InvoiceLine(string Name, string? Code, string Quantity, string UnitPrice, string? Vat, string Amount);

/// <summary>
/// What the A4 invoice of a sale says, as finished text and free of any layout. Built from what the sale stored, so it always agrees with the
/// receipt and the VAT return; the shop's and the customer's details are today's. It carries its own number from the yearly invoice series
/// (INV-2026-000123), given the first time the invoice is made, and names the receipt it was made from. Labels are in English and Arabic.
/// </summary>
public sealed record InvoiceSheet
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"TAX INVOICE" for a sale made while the shop was VAT-registered, "INVOICE" otherwise.</summary>
    public required string Title { get; init; }
    /// <summary>The title in Arabic: "فاتورة ضريبية" or "فاتورة".</summary>
    public required string TitleArabic { get; init; }
    public required string Number { get; init; }
    /// <summary>The receipt the invoice was made from, when the invoice has a number of its own; null otherwise.</summary>
    public string? ReceiptNumber { get; init; }
    public required string Date { get; init; }
    public required string Currency { get; init; }

    public required string StoreName { get; init; }
    /// <summary>Address, phone, email, VAT number: the ones that are filled in.</summary>
    public IReadOnlyList<string> StoreLines { get; private init; } = [];

    public required string CustomerName { get; init; }
    public IReadOnlyList<string> CustomerLines { get; private init; } = [];

    public IReadOnlyList<InvoiceLine> Lines { get; private init; } = [];
    /// <summary>The lines carry a VAT column and their prices include VAT.</summary>
    public bool HasVat { get; private init; }

    /// <summary>From the subtotal down to the total, which is the last row.</summary>
    public IReadOnlyList<InvoiceRow> Totals { get; private init; } = [];
    /// <summary>The VAT and the total in Lebanese pounds and the rate they were worked out at; empty for a sale in pounds.</summary>
    public IReadOnlyList<InvoiceRow> Lbp { get; private init; } = [];
    /// <summary>How the sale was settled: each payment method, and what went on the customer's account.</summary>
    public IReadOnlyList<InvoiceRow> Settled { get; private init; } = [];

    public string? Notes { get; private init; }

    public string FileName => new PrintDocument($"Invoice-{Number}", []).FileName;

    /// <param name="onAccountMethod">The payment method that stands for "on the customer's account": that part was not paid.</param>
    public static InvoiceSheet Of(Receipt receipt, StoreSettings? store, string onAccountMethod)
    {
        var vat = ReceiptVat.Of(receipt);
        var isLbp = receipt.Currency?.Code == "LBP";
        var notation = receipt.Currency?.Notation ?? "";
        // Pounds as "3,436,800 LBP": their Arabic sign runs into the digits of an English invoice.
        string Money(decimal amount) => isLbp
            ? $"{amount.ToString("#,##0.##", Inv)} LBP"
            : $"{(amount < 0 ? "-" : "")}{notation}{Math.Abs(amount).ToString("N2", Inv)}";

        var customer = receipt.Customer;
        var name = !string.IsNullOrWhiteSpace(receipt.CustomerName) ? receipt.CustomerName.Trim() : $"{customer?.FirstName} {customer?.LastName}".Trim();
        var phone = !string.IsNullOrWhiteSpace(receipt.CustomerPhone) ? receipt.CustomerPhone : customer?.PhoneNumber;

        return new InvoiceSheet
        {
            Title = vat is null ? "INVOICE" : "TAX INVOICE",
            TitleArabic = vat is null ? "فاتورة" : "فاتورة ضريبية",
            Number = receipt.InvoiceNumber ?? receipt.ReceiptNumber,
            ReceiptNumber = receipt.InvoiceNumber is null ? null : receipt.ReceiptNumber,
            Date = receipt.ReceiptDate.UtcToLocal().ToString("yyyy-MM-dd", Inv),
            Currency = receipt.Currency?.Code ?? "",
            StoreName = store?.StoreName ?? "",
            StoreLines = Filled(store?.AddressLine1, store?.AddressLine2, store?.Phone, store?.Email, Labelled(vat is null ? "Tax ID" : "VAT No.", store?.TaxId)),
            CustomerName = name.Length == 0 ? "Walk-in customer (زبون نقدي)" : name,
            CustomerLines = Filled(
                customer?.Address,
                string.Join(", ", Filled(customer?.City, customer?.Country)),
                phone,
                string.IsNullOrWhiteSpace(customer?.Email) ? null : customer.Email,
                Labelled("VAT No.", customer?.VatNumber)),
            Lines = receipt.ReceiptItems.Where(i => !i.IsDeleted).Select(item => new InvoiceLine(
                item.ProductName,
                string.IsNullOrWhiteSpace(item.ProductBarcode) ? null : item.ProductBarcode,
                QuantityOf(item),
                Money(item.UnitPrice),
                vat is null ? null : VatOf(item),
                Money(item.LineTotal))).ToList(),
            HasVat = vat is not null,
            Totals = TotalsOf(receipt, vat, Money),
            Lbp = isLbp ? [] : LbpOf(receipt, vat?.VatLbp),
            Settled = SettledOf(receipt, onAccountMethod, Money),
            Notes = string.IsNullOrWhiteSpace(receipt.Notes) ? null : receipt.Notes.Trim(),
        };
    }

    private static List<InvoiceRow> TotalsOf(Receipt receipt, ReceiptVat? vat, Func<decimal, string> money)
    {
        var rows = new List<InvoiceRow>();
        var adjustment = receipt.GetAdjustment();
        var changed = receipt.DiscountAmount > 0 || adjustment != 0;

        // With VAT the subtotal is only worth a row when something was taken off it: otherwise it repeats the total.
        if (vat is null || changed)
            rows.Add(new(vat is null ? "Subtotal" : "Subtotal incl. VAT", money(receipt.SubTotal)) { Arabic = vat is null ? "المجموع الفرعي" : "المجموع الفرعي مع الضريبة" });
        if (receipt.DiscountAmount > 0)
            rows.Add(new($"Discount ({receipt.GetDiscount().PercentageText})", money(-receipt.DiscountAmount)) { Arabic = "الحسم" });
        if (adjustment != 0) rows.Add(new(adjustment > 0 ? "Surcharge" : "Adjustment", money(adjustment)) { Arabic = adjustment > 0 ? "إضافة" : "تعديل" });

        if (vat is null)
        {
            // Tax from before VAT was added on top of the prices.
            if (receipt.TaxAmount > 0) rows.Add(new("Tax", money(receipt.TaxAmount)) { Arabic = "الضريبة" });
            rows.Add(new("Total", money(receipt.TotalAmount), Strong: true) { Arabic = "المجموع" });
            return rows;
        }

        rows.Add(new("Total excl. VAT", money(vat.TotalExcludingVat)) { Arabic = "المجموع قبل الضريبة" });
        rows.Add(new(vat.RatePercent is null ? "VAT" : $"VAT {vat.RateText}", money(vat.Vat)) { Arabic = "الضريبة على القيمة المضافة" });
        rows.Add(new("Total incl. VAT", money(receipt.TotalAmount), Strong: true) { Arabic = "المجموع مع الضريبة" });
        return rows;
    }

    /// <summary>
    /// A sale in dollars states its VAT and its total in pounds, and the rate used (Ministry of Economy pricing rules, VAT law). A sale from
    /// before the rate was kept shows only the VAT in pounds it saved.
    /// </summary>
    private static List<InvoiceRow> LbpOf(Receipt receipt, decimal? vatLbp)
    {
        var rows = new List<InvoiceRow>();
        if (vatLbp is { } lbp) rows.Add(new("VAT in LBP", $"{lbp.ToString("N0", Inv)} LBP") { Arabic = "الضريبة بالليرة اللبنانية" });
        if (receipt.LbpRate is > 0 and { } rate)
        {
            var total = Math.Round(receipt.TotalAmount * rate, 0, MidpointRounding.AwayFromZero);
            rows.Add(new("Total in LBP", $"{total.ToString("N0", Inv)} LBP") { Arabic = "المجموع بالليرة اللبنانية" });
            rows.Add(new("Exchange rate", $"1 {receipt.Currency?.Code} = {rate.ToString("#,##0.##", Inv)} LBP") { Arabic = "سعر الصرف" });
        }
        return rows;
    }

    private static List<InvoiceRow> SettledOf(Receipt receipt, string onAccountMethod, Func<decimal, string> money)
    {
        InvoiceRow Row(string? method, decimal amount) => string.Equals(method, onAccountMethod, StringComparison.OrdinalIgnoreCase)
            ? new("On account, not paid", money(amount)) { Arabic = "على الحساب، غير مدفوع" }
            : new(string.IsNullOrWhiteSpace(method) ? "Paid" : $"Paid, {method}", money(amount)) { Arabic = "مدفوع" };

        // Receipt.AmountPaid is no help here: a sale put wholly on the account stores the full total in it.
        var payments = receipt.ReceiptPayments.Where(p => !p.IsDeleted).ToList();
        return payments.Count > 0
            ? payments.Select(p => Row(p.PaymentMethod?.Name, p.Amount)).ToList()
            : [Row(receipt.PaymentMethod?.Name, receipt.TotalAmount)];
    }

    private static string QuantityOf(ReceiptItem item)
    {
        var number = item.Quantity.ToString("#,##0.###", Inv);
        return string.IsNullOrWhiteSpace(item.Unit) || item.Unit.Equals("piece", StringComparison.OrdinalIgnoreCase) ? number : $"{number} {item.Unit}";
    }

    private static string VatOf(ReceiptItem item) => item.VatTreatment switch
    {
        VatTreatment.Exempt => "Exempt",
        VatTreatment.ZeroRated => "0%",
        _ => $"{(item.TaxRate * 100m).ToString("0.##", Inv)}%",
    };

    /// <summary>"VAT No. 123456-601 (الرقم الضريبي)": the number stays next to its English label, the Arabic follows.</summary>
    private static string? Labelled(string label, string? value) => string.IsNullOrWhiteSpace(value) ? null : $"{label} {value.Trim()} (الرقم الضريبي)";

    private static List<string> Filled(params string?[] lines) => lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!.Trim()).ToList();
}
