using System.Net;
using System.Text.Json;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Reports;

/// <summary>
/// The product report: one product's sales, cost and profit over a period, its stock movement worked back from today's stock, and the sale
/// lines behind the figures. Other tests sell in the shared database too, so this test sells its own product and compares before / after.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ProductReportApiTests
{
    private const int Usd = 1, Cash = 1, Product = 44;

    private readonly ApiFactory _factory;

    public ProductReportApiTests(ApiFactory factory) => _factory = factory;

    private static string Day(int offset) => DateTime.Now.Date.AddDays(offset).ToString("yyyy-MM-dd");

    private async Task PrepareAsync(decimal cost, decimal stock)
    {
        using var scope = Selling(_factory).Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var product = await db.Products.FirstAsync(p => p.Id == Product);
        product.CostPrice = cost;
        product.CurrencyId = Usd;
        product.StockQuantity = stock;
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> Report(HttpClient admin, string from, string to)
    {
        var response = await admin.GetAsync($"/api/v1/reports/product?productId={Product}&from={from}&to={to}");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static decimal Delta(JsonElement after, JsonElement before, params string[] path)
    {
        decimal Read(JsonElement e) => path.Aggregate(e, (current, name) => current.GetProperty(name)).GetDecimal();
        return Read(after) - Read(before);
    }

    [Fact]
    public async Task A_sale_shows_in_the_products_quantity_sales_cost_profit_stock_and_lines()
    {
        var host = Selling(_factory);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var (till, _) = await Cashier(host);
        await PrepareAsync(cost: 1.50m, stock: 100m);
        var before = await Report(admin, Day(0), Day(0));

        var cart = Cart(Usd, [Line(Product, quantity: 4)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
        var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
        var receiptNumber = (await Body(sold)).GetProperty("receiptNumber").GetString();

        var after = await Report(admin, Day(0), Day(0));
        Assert.Equal(Product, after.GetProperty("productId").GetInt32());
        Assert.Equal(1, after.GetProperty("receipts").GetInt32() - before.GetProperty("receipts").GetInt32());
        Assert.Equal(4m, Delta(after, before, "quantitySold"));
        Assert.Equal(total, Delta(after, before, "netSales")); // the shop is not VAT-registered
        Assert.Equal(6.00m, Delta(after, before, "costOfGoods")); // 4 x 1.50
        Assert.Equal(total - 6.00m, Delta(after, before, "profit"));

        // Stock: today's stock (100 - 4) is the end of the period; the 4 sold are in the period's "sold".
        Assert.Equal(96m, after.GetProperty("stockNow").GetDecimal());
        Assert.Equal(96m, after.GetProperty("stock").GetProperty("closing").GetDecimal());
        Assert.Equal(4m, Delta(after, before, "stock", "sold"));
        var stock = after.GetProperty("stock");
        Assert.Equal(stock.GetProperty("closing").GetDecimal(),
            stock.GetProperty("opening").GetDecimal() + stock.GetProperty("received").GetDecimal() + stock.GetProperty("returned").GetDecimal()
            + stock.GetProperty("adjustedIn").GetDecimal() - stock.GetProperty("sold").GetDecimal() - stock.GetProperty("adjustedOut").GetDecimal());

        // Found by its receipt number: the demo data seeds sales later today, which sort as newer when the tests run after midnight.
        var line = after.GetProperty("saleLines").EnumerateArray().Single(l => l.GetProperty("receiptNumber").GetString() == receiptNumber);
        Assert.Equal(receiptNumber, line.GetProperty("receiptNumber").GetString());
        Assert.Equal(4m, line.GetProperty("quantity").GetDecimal());
        Assert.Equal(total, line.GetProperty("total").GetDecimal());
        Assert.Contains(after.GetProperty("days").EnumerateArray(), d => d.GetProperty("date").GetString() == Day(0));

        // A period that ends before today: the sale is not in it, and the stock at its end is today's plus what left since.
        var yesterday = await Report(admin, Day(-1), Day(-1));
        Assert.DoesNotContain(yesterday.GetProperty("saleLines").EnumerateArray(), l => l.GetProperty("receiptNumber").GetString() == receiptNumber);
        Assert.True(yesterday.GetProperty("stock").GetProperty("closing").GetDecimal() >= 100m);

        var csv = await admin.GetAsync($"/api/v1/reports/product.csv?productId={Product}&from={Day(0)}&to={Day(0)}");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("\"Profit\"", text);
        Assert.Contains(receiptNumber!, text);
    }

    [Fact]
    public async Task An_unknown_product_a_backwards_period_and_a_missing_product_are_refused()
    {
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/reports/product?productId=999999&from={Day(0)}&to={Day(0)}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/v1/reports/product?productId={Product}&from={Day(0)}&to={Day(-1)}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/v1/reports/product?from={Day(0)}&to={Day(0)}")).StatusCode);
    }
}
