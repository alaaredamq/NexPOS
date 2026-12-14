using Core.Entities.Sales;
using Core.Enum;

namespace Application.Services.Sales;

/// <summary>
/// A made-up sale for showing what a receipt looks like before any is printed. Small, but with one of everything a style has to place:
/// several pieces, a weighed product, a long name, a discount, and the VAT lines when the shop is registered.
/// </summary>
public static class SampleReceipt
{
    /// <param name="vatRatePercent">The shop's VAT rate, or null when it is not registered.</param>
    /// <param name="arabic">Arabic product and people names, as an Arabic-speaking shop has them.</param>
    public static Receipt Create(decimal? vatRatePercent, bool arabic)
    {
        (string Name, decimal Quantity, string? Unit, decimal Price)[] items = arabic
            ? [("حليب طازج 500 مل", 2, null, 1.50m), ("زيت زيتون بكر ممتاز 1 لتر", 1, null, 14.00m), ("بندورة", 1.25m, "kg", 2.40m)]
            : [("Fresh milk 500 ml", 2, null, 1.50m), ("Extra virgin olive oil 1 L", 1, null, 14.00m), ("Tomatoes", 1.25m, "kg", 2.40m)];

        var subTotal = items.Sum(i => i.Quantity * i.Price);
        const decimal discount = 2m;
        var total = subTotal - discount;
        // The VAT is inside the total, as at checkout.
        var vat = vatRatePercent is > 0 and var rate ? Math.Round(total * rate / (100 + rate), 2) : 0;
        const decimal lbpRate = 89_500m;

        var receipt = new Receipt($"RCP-{DateTime.Now:yyyyMMdd}-001", orderId: 42, null, 0, subTotal, vat, discount, total, 0, 0)
        {
            TaxIncluded = vatRatePercent is not null,
            TaxAmountLbp = vatRatePercent is null ? null : Math.Round(vat * lbpRate),
            Currency = new Currency("US Dollar", 1f, true, true, "USD", "$"),
            PaymentMethod = new PaymentMethod("Cash"),
            CustomerName = arabic ? "رنا خوري" : "Rana Khoury",
            AmountPaid = 20m,
            ChangeAmount = 20m - total,
        };
        foreach (var item in items)
        {
            receipt.ReceiptItems.Add(new ReceiptItem(0, 0, item.Name, item.Quantity, item.Price, 0, null, item.Unit)
            {
                LineTotal = item.Quantity * item.Price,
                TaxRate = (vatRatePercent ?? 0) / 100m,
                VatTreatment = vatRatePercent is null ? null : VatTreatment.Standard,
            });
        }
        return receipt;
    }
}
