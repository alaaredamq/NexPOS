using Core.Entities.Sales;
using Infrastructure.Repositories.PrinterTransport;
using Xunit;

namespace Tests.Services;

/// <summary>A slip of a sale in dollars states its total in pounds and the rate, as the Ministry of Economy's pricing rules ask.</summary>
public sealed class ReceiptLbpRowsTests
{
    private static Receipt Sale(string code, decimal? rate) => new("RCP-1", orderId: 1, customerId: null, cashierId: 1, subTotal: 12.40m, taxAmount: 0m,
        discountAmount: 0m, totalAmount: 12.40m, paymentMethodId: 1, currencyId: 1)
    {
        LbpRate = rate,
        Currency = new Currency(code, 1f, code == "USD", true, code, code == "USD" ? "$" : "ل.ل"),
    };

    [Fact]
    public void A_dollar_sale_shows_its_total_in_pounds_and_the_rate()
    {
        var rows = ReceiptContent.LbpRows(Sale("USD", 89500m));

        Assert.Equal([new ReceiptRow("Total in LBP", "1,109,800 LBP"), new ReceiptRow("Rate", "1 USD = 89,500 LBP")], rows);
        Assert.Equal(rows, ReceiptContent.Of(Sale("USD", 89500m), null).Vat); // printed even by a shop without VAT
    }

    [Fact]
    public void A_sale_in_pounds_or_one_without_a_rate_adds_nothing()
    {
        Assert.Empty(ReceiptContent.LbpRows(Sale("LBP", 1m)));
        Assert.Empty(ReceiptContent.LbpRows(Sale("USD", null)));
    }
}
