using System.Net;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Pos;

/// <summary>
/// The papers around a sale: the delivery note of a receipt (items and quantities, no prices) and the proforma invoice of a cart (priced
/// like checkout, but nothing is sold, saved or taken from stock). Both print on the receipt printer or download as an A4 PDF.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SaleDocumentsApiTests
{
    private const int Usd = 1, Cash = 1, Product = 45, Elias = 8;

    private readonly ApiFactory _factory;

    public SaleDocumentsApiTests(ApiFactory factory) => _factory = factory;

    private static async Task AssertPdf(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await response.Content.ReadAsByteArrayAsync())[..4]));
    }

    [Fact]
    public async Task A_receipt_has_a_delivery_note_as_a_pdf_and_on_the_printer()
    {
        var host = Selling(_factory);
        var (till, _) = await Cashier(host);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var cart = Cart(Usd, [Line(Product, quantity: 2)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
        var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash, customerId: Elias, allowInsufficientStock: true)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
        var receiptId = (await Body(sold)).GetProperty("receiptId").GetInt32();

        await AssertPdf(await admin.GetAsync($"/api/v1/receipts/{receiptId}/delivery-note/pdf"));
        var print = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{receiptId}/delivery-note/print"));
        Assert.Equal(HttpStatusCode.OK, print.StatusCode);
        Assert.Equal($"/api/v1/receipts/{receiptId}/delivery-note/pdf", (await Body(print)).GetProperty("pdfUrl").GetString());

        await AssertProblem(await admin.GetAsync("/api/v1/receipts/999999/delivery-note/pdf"), HttpStatusCode.NotFound, "receipt_not_found");
    }

    [Fact]
    public async Task A_receipt_has_an_a4_invoice_until_it_is_voided()
    {
        var host = Selling(_factory);
        var (till, _) = await Cashier(host);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var cart = Cart(Usd, [Line(Product, quantity: 2)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
        var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash, customerId: Elias, allowInsufficientStock: true)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
        var receiptId = (await Body(sold)).GetProperty("receiptId").GetInt32();

        var invoice = await admin.GetAsync($"/api/v1/receipts/{receiptId}/invoice/pdf");
        await AssertPdf(invoice);
        Assert.StartsWith("Invoice-INV-", invoice.Content.Headers.ContentDisposition?.FileNameStar ?? invoice.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        var voided = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{receiptId}/void", new { reason = "Wrong customer" }));
        Assert.True(voided.StatusCode == HttpStatusCode.OK, await voided.Content.ReadAsStringAsync());
        await AssertProblem(await admin.GetAsync($"/api/v1/receipts/{receiptId}/invoice/pdf"), HttpStatusCode.Conflict, "receipt_already_void");
        await AssertProblem(await admin.GetAsync("/api/v1/receipts/999999/invoice/pdf"), HttpStatusCode.NotFound, "receipt_not_found");
    }

    [Fact]
    public async Task The_first_invoice_of_a_sale_takes_the_next_number_of_the_year_and_keeps_it()
    {
        var host = Selling(_factory);
        var (till, _) = await Cashier(host);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        async Task<int> Sell()
        {
            var cart = Cart(Usd, [Line(Product, quantity: 1)]);
            var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
            var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash, allowInsufficientStock: true)));
            Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
            return (await Body(sold)).GetProperty("receiptId").GetInt32();
        }
        async Task<string?> InvoiceOf(int id) => (await Body(await admin.GetAsync($"/api/v1/receipts/{id}"))).GetProperty("invoiceNumber").GetString();
        static int Place(string number) => int.Parse(number[^6..]);

        var first = await Sell();
        var second = await Sell();
        Assert.Null(await InvoiceOf(first)); // no invoice yet, no number

        // The later sale is invoiced first: numbers follow the order invoices are made in, with no gaps.
        await AssertPdf(await admin.GetAsync($"/api/v1/receipts/{second}/invoice/pdf"));
        await AssertPdf(await admin.GetAsync($"/api/v1/receipts/{first}/invoice/pdf"));
        var secondNumber = await InvoiceOf(second);
        var firstNumber = await InvoiceOf(first);
        Assert.Matches(@"^INV-\d{4}-\d{6}$", secondNumber!);
        Assert.Equal(Place(secondNumber!) + 1, Place(firstNumber!));

        // A second copy carries the same number.
        await AssertPdf(await admin.GetAsync($"/api/v1/receipts/{second}/invoice/pdf"));
        Assert.Equal(secondNumber, await InvoiceOf(second));
    }

    [Fact]
    public async Task A_proforma_prices_the_cart_without_selling_anything()
    {
        var (till, _) = await Cashier(Selling(_factory));
        var stock = await StockOf(till, Product);
        var balance = await BalanceOf(till, "Elias Sfeir");
        var cart = Cart(Usd, [Line(Product, quantity: 3)], discountPercentage: 10m);

        await AssertPdf(await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/proforma/pdf", new { cart, customerId = Elias, validDays = 14, notes = "Delivery Friday" })));
        var print = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/proforma/print", new { cart, customerId = (int?)null }));
        Assert.Equal(HttpStatusCode.OK, print.StatusCode);
        Assert.True((await Body(print)).TryGetProperty("printed", out _));

        Assert.Equal(stock, await StockOf(till, Product));
        Assert.Equal(balance, await BalanceOf(till, "Elias Sfeir"));
    }

    [Fact]
    public async Task A_proforma_refuses_an_empty_cart_an_unknown_customer_and_an_unknown_product()
    {
        var (till, _) = await Cashier(Selling(_factory));

        Assert.Equal(HttpStatusCode.BadRequest, (await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/proforma/pdf", new { cart = Cart(Usd, []) }))).StatusCode);
        await AssertProblem(await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/proforma/pdf", new { cart = Cart(Usd, [Line(Product)]), customerId = 99999 })),
            HttpStatusCode.Conflict, "customer_not_found");
        await AssertProblem(await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/proforma/pdf", new { cart = Cart(Usd, [Line(99999)]) })),
            HttpStatusCode.NotFound, "product_not_found");
    }
}
