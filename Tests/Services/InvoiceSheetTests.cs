using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.Entities.Users;
using Core.Enum;
using Core.Printing;
using Infrastructure.Repositories.PrinterTransport;
using Xunit;

namespace Tests.Services;

/// <summary>The A4 invoice of a sale: who sold, who bought (with both VAT numbers), the VAT inside the total, and what was really paid.</summary>
public sealed class InvoiceSheetTests
{
    private const string OnAccount = "Customer Debt";

    private static readonly StoreSettings Store = new() { StoreName = "Shop", AddressLine1 = "Hamra", Phone = "01 234 567", TaxId = "123456-601" };

    private static Receipt Sale(bool vat = true, decimal total = 15.55m, decimal discount = 0m)
    {
        var receipt = new Receipt("RCP-9", orderId: 1, customerId: 2, cashierId: 1, subTotal: 15.55m, taxAmount: vat ? 1.10m : 0m, discountAmount: discount,
            totalAmount: total, paymentMethodId: 1, currencyId: 1)
        {
            TaxIncluded = vat,
            TaxAmountLbp = vat ? 98450m : null,
            LbpRate = vat ? 89500m : null,
            Currency = new Currency("US Dollar", 1f, true, true, "USD", "$"),
            Customer = new Customer("Cedar", "Trading", "", "03 111 222", "Main road", "Tripoli") { VatNumber = "987654-601" },
        };
        receipt.ReceiptItems.Add(new ReceiptItem(0, 1, "Shampoo", 1m, 11.10m, 0m)
            { TaxRate = vat ? 0.11m : 0m, TaxAmount = vat ? 1.10m : 0m, LineTotal = 11.10m, VatTreatment = vat ? VatTreatment.Standard : null });
        receipt.ReceiptItems.Add(new ReceiptItem(0, 2, "Bread", 1m, 4.45m, 0m) { LineTotal = 4.45m, VatTreatment = vat ? VatTreatment.Exempt : null });
        return receipt;
    }

    private static void Pay(Receipt receipt, string method, decimal amount)
        => receipt.ReceiptPayments.Add(new ReceiptPayment(0, 1, amount) { PaymentMethod = new PaymentMethod(method, false) });

    private static string Value(IEnumerable<InvoiceRow> rows, string label) => Assert.Single(rows, r => r.Label == label).Value;

    [Fact]
    public void A_vat_sale_is_a_tax_invoice_with_both_vat_numbers()
    {
        var invoice = InvoiceSheet.Of(Sale(), Store, OnAccount);

        Assert.Equal("TAX INVOICE", invoice.Title);
        Assert.Equal("فاتورة ضريبية", invoice.TitleArabic);
        Assert.Equal("RCP-9", invoice.Number);
        Assert.Null(invoice.ReceiptNumber);
        Assert.Contains("VAT No. 123456-601 (الرقم الضريبي)", invoice.StoreLines);
        Assert.Equal("Cedar Trading", invoice.CustomerName);
        Assert.Equal(["Main road", "Tripoli", "03 111 222", "VAT No. 987654-601 (الرقم الضريبي)"], invoice.CustomerLines);
        Assert.Equal(["11%", "Exempt"], invoice.Lines.Select(l => l.Vat));
    }

    [Fact]
    public void The_vat_is_shown_inside_the_total_and_in_pounds()
    {
        var invoice = InvoiceSheet.Of(Sale(), Store, OnAccount);

        Assert.Equal("$14.45", Value(invoice.Totals, "Total excl. VAT"));
        Assert.Equal("$1.10", Value(invoice.Totals, "VAT 11%"));
        Assert.Equal(new InvoiceRow("Total incl. VAT", "$15.55", Strong: true) { Arabic = "المجموع مع الضريبة" }, invoice.Totals[^1]);
        Assert.All(invoice.Totals.Concat(invoice.Lbp), r => Assert.False(string.IsNullOrEmpty(r.Arabic)));
        Assert.DoesNotContain(invoice.Totals, r => r.Label.StartsWith("Subtotal"));
        Assert.Equal("98,450 LBP", Value(invoice.Lbp, "VAT in LBP"));
        Assert.Equal("1 USD = 89,500 LBP", Value(invoice.Lbp, "Exchange rate"));
        Assert.Equal("1,391,725 LBP", Value(invoice.Lbp, "Total in LBP"));
    }

    [Fact]
    public void A_dollar_sale_without_vat_still_states_its_total_in_pounds()
    {
        var receipt = Sale(vat: false);
        receipt.LbpRate = 89500m;

        var invoice = InvoiceSheet.Of(receipt, Store, OnAccount);

        Assert.Equal(["Total in LBP", "Exchange rate"], invoice.Lbp.Select(r => r.Label));
        Assert.Equal("1,391,725 LBP", invoice.Lbp[0].Value);
    }

    [Fact]
    public void An_invoice_with_its_own_number_names_the_receipt_it_was_made_from()
    {
        var receipt = Sale();
        receipt.InvoiceNumber = "INV-2026-000007";

        var invoice = InvoiceSheet.Of(receipt, Store, OnAccount);

        Assert.Equal("INV-2026-000007", invoice.Number);
        Assert.Equal("RCP-9", invoice.ReceiptNumber);
        Assert.Equal("Invoice-INV-2026-000007", invoice.FileName);
    }

    [Fact]
    public void A_discount_and_a_rounding_are_shown_from_the_subtotal_down()
    {
        var invoice = InvoiceSheet.Of(Sale(total: 13.50m, discount: 2m), Store, OnAccount);

        Assert.Equal("$15.55", Value(invoice.Totals, "Subtotal incl. VAT"));
        Assert.Equal("-$2.00", Assert.Single(invoice.Totals, r => r.Label.StartsWith("Discount (")).Value);
        Assert.Equal("-$0.05", Value(invoice.Totals, "Adjustment"));
        Assert.Equal("$13.50", invoice.Totals[^1].Value);
    }

    [Fact]
    public void A_shop_without_vat_gets_a_plain_invoice()
    {
        var invoice = InvoiceSheet.Of(Sale(vat: false), Store, OnAccount);

        Assert.Equal("INVOICE", invoice.Title);
        Assert.False(invoice.HasVat);
        Assert.Contains("Tax ID 123456-601 (الرقم الضريبي)", invoice.StoreLines);
        Assert.All(invoice.Lines, l => Assert.Null(l.Vat));
        Assert.DoesNotContain(invoice.Totals, r => r.Label.Contains("VAT"));
        Assert.Empty(invoice.Lbp);
    }

    [Fact]
    public void A_sale_on_the_customers_account_is_never_called_paid()
    {
        var whole = Sale(); // AmountPaid holds the full total here, as checkout stores it
        Pay(whole, OnAccount, 15.55m);
        Assert.Equal([("On account, not paid", "$15.55")], InvoiceSheet.Of(whole, Store, OnAccount).Settled.Select(r => (r.Label, r.Value)));

        var part = Sale();
        Pay(part, "Cash", 5m);
        Pay(part, OnAccount, 10.55m);
        Assert.Equal([("Paid, Cash", "$5.00"), ("On account, not paid", "$10.55")], InvoiceSheet.Of(part, Store, OnAccount).Settled.Select(r => (r.Label, r.Value)));
    }

    [Fact]
    public void A_walk_in_sale_and_missing_shop_settings_still_make_an_invoice()
    {
        var receipt = Sale();
        receipt.Customer = null;

        var invoice = InvoiceSheet.Of(receipt, null, OnAccount);

        Assert.Equal("Walk-in customer (زبون نقدي)", invoice.CustomerName);
        Assert.Empty(invoice.CustomerLines);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(new InvoicePdfBuilder().Build(invoice)[..4]));
    }

    [Fact]
    public void A_sale_in_pounds_says_lbp_and_does_not_repeat_its_vat_in_pounds()
    {
        var receipt = Sale();
        receipt.Currency = new Currency("Lebanese Pound", 89500f, false, true, "LBP", "ل.ل");
        receipt.TotalAmount = receipt.SubTotal = 4242300m;

        var invoice = InvoiceSheet.Of(receipt, Store, OnAccount);

        Assert.Equal("4,242,300 LBP", invoice.Totals[^1].Value);
        Assert.Empty(invoice.Lbp);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(60, 4)]
    public void A_long_invoice_runs_onto_more_pages(int lines, int pages)
    {
        var receipt = Sale();
        receipt.Notes = "Deliver to the back entrance before 10:00.\nCall the manager on arrival.";
        for (var i = receipt.ReceiptItems.Count; i < lines; i++)
            receipt.ReceiptItems.Add(new ReceiptItem(0, i, $"حليب كامل الدسم 500 مل {i}", 2m, 1.50m, 0m, productBarcode: $"52800000000{i:D2}") { LineTotal = 3m, VatTreatment = VatTreatment.Standard, TaxRate = 0.11m });

        var pdf = System.Text.Encoding.Latin1.GetString(new InvoicePdfBuilder().Build(InvoiceSheet.Of(receipt, Store, OnAccount)));

        Assert.Equal(pages, System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type\s*/Page\b(?!s)").Count);
    }
}
