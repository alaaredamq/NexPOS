using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.Enum;
using Infrastructure.Repositories.PrinterTransport;
using Xunit;

namespace Tests.Services;

/// <summary>The printed slip of a VAT-registered shop's sale: VAT number, the VAT inside the total, the LBP amount and the exempt mark.</summary>
public sealed class ReceiptVatPrintTests
{
    private static Receipt VatReceipt()
    {
        var receipt = new Receipt("RCP-9", orderId: 1, customerId: null, cashierId: 1, subTotal: 15.55m, taxAmount: 1.10m, discountAmount: 0m,
            totalAmount: 15.55m, paymentMethodId: 1, currencyId: 1)
        {
            TaxIncluded = true,
            TaxAmountLbp = 98450m,
            Currency = new Currency("US Dollar", 1f, true, true, "USD", "$"),
        };
        receipt.ReceiptItems.Add(new ReceiptItem(0, 1, "Shampoo", 1m, 11.10m, 0m) { TaxRate = 0.11m, TaxAmount = 1.10m, LineTotal = 11.10m, VatTreatment = VatTreatment.Standard });
        receipt.ReceiptItems.Add(new ReceiptItem(0, 2, "Bread", 1m, 4.45m, 0m) { TaxRate = 0m, TaxAmount = 0m, LineTotal = 4.45m, VatTreatment = VatTreatment.Exempt });
        return receipt;
    }

    [Fact]
    public void A_vat_receipt_shows_the_vat_inside_the_total_and_never_adds_it()
    {
        var text = new EscPosBuilder().BuildPreviewText(VatReceipt(), new StoreSettings { StoreName = "Shop", TaxId = "123456-601" });

        Assert.Contains("VAT No: 123456-601", text);
        Assert.Contains("Bread (E)", text);
        Assert.DoesNotContain("Shampoo (", text);
        Assert.Matches(@"TOTAL:\s+\$15\.55", text);
        Assert.Matches(@"Total excl\. VAT:\s+\$14\.45", text);
        Assert.Matches(@"VAT 11%:\s+\$1\.10", text);
        Assert.Matches(@"VAT in LBP:\s+98,450 LBP", text);
        Assert.Contains("E = exempt", text);
        Assert.Contains("Prices include VAT", text);
        Assert.DoesNotContain("Tax:", text);
        Assert.DoesNotContain("Adjustment", text);
    }

    [Fact]
    public void A_receipt_from_before_vat_keeps_its_old_layout()
    {
        var receipt = new Receipt("RCP-8", 1, null, 1, 10m, 0m, 0m, 10m, 1, 1) { Currency = new Currency("US Dollar", 1f, true, true, "USD", "$") };
        receipt.ReceiptItems.Add(new ReceiptItem(0, 1, "Bread", 1m, 10m, 0m));

        var text = new EscPosBuilder().BuildPreviewText(receipt, new StoreSettings { StoreName = "Shop", TaxId = "123" });

        Assert.Contains("Tax ID: 123", text);
        Assert.DoesNotContain("VAT", text);
    }
}
