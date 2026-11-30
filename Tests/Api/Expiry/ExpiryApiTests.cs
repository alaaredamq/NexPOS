using System.Net;
using System.Text.Json;
using Application.Services.Notifications;
using Core.Entities.Notifications;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Expiry;

/// <summary>
/// Expiry dates: stock that came in on different dates stays in its own batch ("20 until X, 30 until Y"); selling takes the batch that
/// expires first and a cancelled sale puts the units back where they were; each batch inside the alert period gets its own alert.
/// Each test makes its own product so the batches are its own.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ExpiryApiTests : CatalogApiTestBase
{
    private const int Usd = 1, Cash = 1;

    public ExpiryApiTests(ApiFactory factory) : base(factory)
    {
    }

    private static string Day(int offset) => DateTime.Now.Date.AddDays(offset).ToString("yyyy-MM-dd");

    private static async Task<int> SupplierAsync(HttpClient admin)
    {
        var currencyId = (await Body(await admin.GetAsync("/api/v1/suppliers/options"))).GetProperty("defaultCurrencyId").GetInt32();
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/suppliers",
            new Dictionary<string, object?> { ["name"] = $"ExpSup-{Guid.NewGuid():N}"[..20], ["currencyId"] = currencyId, ["isActive"] = true }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task<int> ProductAsync(HttpClient admin, int supplierId, decimal stock)
    {
        var lookups = await Body(await admin.GetAsync("/api/v1/products/lookups"));
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/products", new Dictionary<string, object?>
        {
            ["name"] = $"Laziza-{Guid.NewGuid():N}"[..18],
            ["barcode"] = "E" + Guid.NewGuid().ToString("N")[..12],
            ["categoryId"] = lookups.GetProperty("categories")[0].GetProperty("id").GetInt32(),
            ["supplierId"] = supplierId,
            ["currencyId"] = 0,
            ["purchasePrice"] = 1m,
            ["sellingPrice"] = 2m,
            ["stockQuantity"] = stock,
            ["minStockLevel"] = 0m,
            ["isActive"] = true,
            ["unit"] = "piece",
        }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task AddStockAsync(HttpClient admin, int productId, decimal quantity, string? expiry)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/inventory/{productId}/adjust",
            new { type = "add", quantity, reason = "delivery", expiryDate = expiry }));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> ExpiryAsync(HttpClient admin, int productId)
        => await Body(await admin.GetAsync($"/api/v1/expiry/products/{productId}"));

    private static List<(string Date, decimal Quantity)> Batches(JsonElement expiry)
        => expiry.GetProperty("batches").EnumerateArray().Select(b => (b.GetProperty("expiryDate").GetString()!, b.GetProperty("quantity").GetDecimal())).ToList();

    private async Task<List<Alert>> AlertsForAsync(int productId)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IExpiryAlertService>().CheckAsync();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        return (await db.Alerts.AsNoTracking().Where(a => a.Type == AlertType.ExpiredProduct && a.Status == AlertStatus.Active).ToListAsync())
            .Where(a => a.Metadata != null && a.Metadata.Contains($"\"ProductId\":{productId},")).ToList();
    }

    private async Task SetAlertDaysAsync(HttpClient admin, int days)
        => Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/expiry/settings", new { alertDays = days }))).StatusCode);

    [Fact]
    public async Task Twenty_until_one_date_and_thirty_until_another_stay_apart_sell_earliest_first_and_alert_one_by_one()
    {
        var admin = await Admin();
        var product = await ProductAsync(admin, await SupplierAsync(admin), stock: 0m);
        await AddStockAsync(admin, product, 20m, Day(10));
        await AddStockAsync(admin, product, 30m, Day(20));

        var expiry = await ExpiryAsync(admin, product);
        Assert.Equal([(Day(10), 20m), (Day(20), 30m)], Batches(expiry));
        Assert.Equal(0m, expiry.GetProperty("undated").GetDecimal());

        // Both dates inside a 30-day period: one alert for each batch, each with its own quantity.
        await SetAlertDaysAsync(admin, 30);
        var alerts = await AlertsForAsync(product);
        Assert.Equal(2, alerts.Count);
        Assert.Contains(alerts, a => a.Message.StartsWith("20 of"));
        Assert.Contains(alerts, a => a.Message.StartsWith("30 of"));

        // Only the earlier date inside a 15-day period: the later batch's alert goes away.
        await SetAlertDaysAsync(admin, 15);
        alerts = await AlertsForAsync(product);
        Assert.Single(alerts);
        Assert.StartsWith("20 of", alerts[0].Message);

        // Selling 25 empties the earlier batch and takes 5 from the later one; cancelling the sale puts them back.
        var host = Selling(Factory);
        var (till, _) = await Tests.Api.Pos.PosTestKit.Cashier(host);
        var cart = Cart(Usd, [Line(product, quantity: 25)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
        var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
        Assert.Equal([(Day(20), 25m)], Batches(await ExpiryAsync(admin, product)));
        Assert.Empty(await AlertsForAsync(product)); // the batch that was close is sold out

        var (seller, _) = await Tests.Api.Pos.PosTestKit.SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var voided = await seller.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{(await Body(sold)).GetProperty("receiptId").GetInt32()}/void", new { reason = "test" }));
        Assert.Equal(HttpStatusCode.OK, voided.StatusCode);
        Assert.Equal([(Day(10), 20m), (Day(20), 30m)], Batches(await ExpiryAsync(admin, product)));

        var overview = await Body(await admin.GetAsync("/api/v1/expiry?withinDays=15"));
        Assert.Contains(overview.GetProperty("batches").EnumerateArray(), b => b.GetProperty("productId").GetInt32() == product && b.GetProperty("status").GetString() == "soon");
        Assert.DoesNotContain(overview.GetProperty("batches").EnumerateArray(), b => b.GetProperty("productId").GetInt32() == product && b.GetProperty("expiryDate").GetString() == Day(20));
        await SetAlertDaysAsync(admin, 30);
    }

    [Fact]
    public async Task Units_removed_by_hand_leave_the_earliest_batch_and_an_expired_batch_says_so()
    {
        var admin = await Admin();
        var product = await ProductAsync(admin, await SupplierAsync(admin), stock: 0m);
        await AddStockAsync(admin, product, 5m, Day(-2));
        await AddStockAsync(admin, product, 8m, Day(40));
        await AddStockAsync(admin, product, 3m, null); // no date

        var removed = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/inventory/{product}/adjust", new { type = "remove", quantity = 4m, reason = "thrown away" }));
        Assert.True(removed.IsSuccessStatusCode);

        var expiry = await ExpiryAsync(admin, product);
        Assert.Equal([(Day(-2), 1m), (Day(40), 8m)], Batches(expiry));
        Assert.Equal(3m, expiry.GetProperty("undated").GetDecimal());
        var expired = expiry.GetProperty("batches")[0];
        Assert.Equal("expired", expired.GetProperty("status").GetString());
        Assert.Equal(-2, expired.GetProperty("daysLeft").GetInt32());

        var alerts = await AlertsForAsync(product);
        Assert.Contains(alerts, a => a.Title.StartsWith("Expired:"));
    }

    [Fact]
    public async Task Existing_units_get_a_date_up_to_what_is_undated_and_a_batch_can_be_corrected()
    {
        var admin = await Admin();
        var product = await ProductAsync(admin, await SupplierAsync(admin), stock: 10m);

        var dated = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/expiry/products/{product}/batches", new { expiryDate = Day(60), quantity = 4m }));
        Assert.Equal(HttpStatusCode.OK, dated.StatusCode);
        Assert.Equal(6m, (await Body(dated)).GetProperty("undated").GetDecimal());

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/expiry/products/{product}/batches", new { expiryDate = Day(70), quantity = 7m })),
            HttpStatusCode.BadRequest, "not_enough_undated");

        var batchId = (await ExpiryAsync(admin, product)).GetProperty("batches")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/expiry/batches/{batchId}", new { quantity = 2m }))).StatusCode);
        Assert.Equal(8m, (await ExpiryAsync(admin, product)).GetProperty("undated").GetDecimal());
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/expiry/batches/{batchId}", new { quantity = 11m })),
            HttpStatusCode.BadRequest, "not_enough_undated");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/expiry/products/999999")).StatusCode);
    }

    [Fact]
    public async Task A_purchase_line_with_a_date_makes_a_batch_that_cancelling_the_purchase_takes_back()
    {
        var admin = await Admin();
        var supplier = await SupplierAsync(admin);
        var product = await ProductAsync(admin, supplier, stock: 4m); // 4 undated already on the shelf

        var bought = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/purchases", new
        {
            supplierId = supplier,
            discountPercent = 0m,
            amountPaid = 0m,
            lines = new object[] { new { productId = product, quantity = 12m, unitCost = 1m, expiryDate = Day(90) } },
        }));
        Assert.True(bought.StatusCode == HttpStatusCode.Created, await bought.Content.ReadAsStringAsync());
        var purchase = await Body(bought);
        Assert.Equal(Day(90), purchase.GetProperty("items")[0].GetProperty("expiryDate").GetString());

        var expiry = await ExpiryAsync(admin, product);
        Assert.Equal([(Day(90), 12m)], Batches(expiry));
        Assert.Equal(4m, expiry.GetProperty("undated").GetDecimal());

        var cancelled = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/purchases/{purchase.GetProperty("id").GetInt32()}/cancel", new { reason = "wrong supplier" }));
        Assert.True(cancelled.IsSuccessStatusCode, await cancelled.Content.ReadAsStringAsync());
        expiry = await ExpiryAsync(admin, product);
        Assert.Empty(Batches(expiry));
        Assert.Equal(4m, expiry.GetProperty("undated").GetDecimal());
    }
}
