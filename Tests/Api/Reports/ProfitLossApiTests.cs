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
/// Profit and loss: sales less VAT, less the cost of the goods as it was at the sale (not as it is today), less expenses. Other tests
/// sell and spend in the shared database too, so each check compares the statement before and after this test's own sale and expense.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ProfitLossApiTests
{
    private const int Usd = 1, Cash = 1, Product = 41;

    private readonly ApiFactory _factory;

    public ProfitLossApiTests(ApiFactory factory) => _factory = factory;

    private async Task SetCostAsync(decimal cost)
    {
        using var scope = Selling(_factory).Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var product = await db.Products.FirstAsync(p => p.Id == Product);
        product.CostPrice = cost;
        product.CurrencyId = Usd;
        await db.SaveChangesAsync();
    }

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    private static async Task<JsonElement> Statement(HttpClient admin)
        => await Body(await admin.GetAsync($"/api/v1/reports/profit-loss?from={Today}&to={Today}"));

    private static decimal Delta(JsonElement after, JsonElement before, string field) => after.GetProperty(field).GetDecimal() - before.GetProperty(field).GetDecimal();

    [Fact]
    public async Task Net_profit_is_sales_less_vat_less_the_cost_at_the_sale_less_expenses()
    {
        var host = Selling(_factory);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var (till, _) = await Cashier(host);
        await SetCostAsync(2.00m);
        var before = await Statement(admin);

        var cart = Cart(Usd, [Line(Product, quantity: 3)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
        var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());

        var expense = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses", new { category = "Water", amount = 7.50m, currencyId = Usd, paidFrom = "other" }));
        Assert.Equal(HttpStatusCode.Created, expense.StatusCode);

        var after = await Statement(admin);
        Assert.Equal(1, after.GetProperty("salesCount").GetInt32() - before.GetProperty("salesCount").GetInt32());
        Assert.Equal(total, Delta(after, before, "netSales")); // the shop is not VAT-registered: no VAT in the sales
        Assert.Equal(6.00m, Delta(after, before, "costOfGoods")); // 3 x 2.00
        Assert.Equal(7.50m, Delta(after, before, "expenses"));
        Assert.Equal(total - 6.00m - 7.50m, Delta(after, before, "netProfit"));
        Assert.Contains(after.GetProperty("expensesByCategory").EnumerateArray(), c => c.GetProperty("category").GetString() == "Water");

        // The cost price changes afterwards: the sale keeps the cost it had, so the past profit does not move.
        await SetCostAsync(5.00m);
        var later = await Statement(admin);
        Assert.Equal(after.GetProperty("costOfGoods").GetDecimal(), later.GetProperty("costOfGoods").GetDecimal());

        var csv = await admin.GetAsync($"/api/v1/reports/profit-loss.csv?from={Today}&to={Today}");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("\"Net profit\"", await csv.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_registered_shop_counts_its_sales_without_their_vat_and_its_expenses_without_theirs()
    {
        var host = Selling(_factory);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var (till, _) = await Cashier(host);
        await SetCostAsync(1.00m);
        var before = await Statement(admin);

        decimal saleVat;
        decimal total;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            (await db.StoreSettings.OrderBy(s => s.Id).FirstAsync()).VatRegistered = true;
            await db.SaveChangesAsync();
        }
        try
        {
            var cart = Cart(Usd, [Line(Product, quantity: 2)]);
            total = (await Price(till, cart)).GetProperty("total").GetDecimal();
            var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash)));
            saleVat = (await Body(sold)).GetProperty("taxAmount").GetDecimal();
            Assert.Equal(HttpStatusCode.Created, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses",
                new { category = "Internet & phone", amount = 22.20m, vatAmount = 2.20m, currencyId = Usd, paidFrom = "other" }))).StatusCode);
        }
        finally
        {
            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            (await db.StoreSettings.OrderBy(s => s.Id).FirstAsync()).VatRegistered = false;
            await db.SaveChangesAsync();
        }

        var after = await Statement(admin);
        Assert.True(saleVat > 0);
        Assert.Equal(saleVat, Delta(after, before, "vat"));
        Assert.Equal(total - saleVat, Delta(after, before, "netSales"));
        Assert.Equal(20.00m, Delta(after, before, "expenses")); // 22.20 less the 2.20 VAT the shop claims back
    }

    [Fact]
    public async Task Basic_is_not_limited_to_a_week_and_a_backwards_range_is_refused()
    {
        var (admin, _) = await SignedIn(_factory, ApiFactory.AdminUser, ApiFactory.AdminPin);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/reports/profit-loss?from=2026-01-01&to=2026-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/reports/profit-loss?from=2026-10-31&to=2026-10-01")).StatusCode);
    }
}
