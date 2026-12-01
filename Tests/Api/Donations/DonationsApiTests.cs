using System.Net;
using System.Text.Json;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Xunit;

namespace Tests.Api.Donations;

/// <summary>
/// Donations: goods given away leave stock with no sale and no money, show in the product's history, take the earliest expiry batch first,
/// and come back when the donation is cancelled. Each test makes its own product.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DonationsApiTests : CatalogApiTestBase
{
    public DonationsApiTests(ApiFactory factory) : base(factory)
    {
    }

    private static string Day(int offset) => DateTime.Now.Date.AddDays(offset).ToString("yyyy-MM-dd");

    private static async Task<int> ProductAsync(HttpClient admin, decimal stock, decimal cost = 2m)
    {
        var lookups = await Body(await admin.GetAsync("/api/v1/products/lookups"));
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/products", new Dictionary<string, object?>
        {
            ["name"] = $"Rice-{Guid.NewGuid():N}"[..16],
            ["barcode"] = "D" + Guid.NewGuid().ToString("N")[..12],
            ["categoryId"] = lookups.GetProperty("categories")[0].GetProperty("id").GetInt32(),
            ["supplierId"] = lookups.GetProperty("suppliers")[0].GetProperty("id").GetInt32(),
            ["currencyId"] = 0,
            ["purchasePrice"] = cost,
            ["sellingPrice"] = 5m,
            ["stockQuantity"] = stock,
            ["minStockLevel"] = 0m,
            ["isActive"] = true,
            ["unit"] = "piece",
        }));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task<decimal> StockAsync(HttpClient admin, int productId)
        => (await Body(await admin.GetAsync($"/api/v1/products/{productId}"))).GetProperty("stockQuantity").GetDecimal();

    [Fact]
    public async Task Goods_given_away_leave_stock_show_in_history_and_come_back_when_cancelled()
    {
        var admin = await Admin();
        var product = await ProductAsync(admin, stock: 10m, cost: 2m);
        // 4 of the 10 expire soon: the donation takes those first.
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/expiry/products/{product}/batches", new { expiryDate = Day(5), quantity = 4m }))).StatusCode);

        var created = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/donations",
            new { recipient = "Saint Joseph association", notes = "Ramadan boxes", lines = new[] { new { productId = product, quantity = 6m } } }));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var donation = await Body(created);
        Assert.StartsWith("DON-", donation.GetProperty("number").GetString());
        Assert.Equal(12m, donation.GetProperty("totalCost").GetDecimal()); // 6 x 2.00 cost
        Assert.Equal(4m, await StockAsync(admin, product));

        var expiry = await Body(await admin.GetAsync($"/api/v1/expiry/products/{product}"));
        Assert.Equal(0, expiry.GetProperty("batches").GetArrayLength()); // the 4 that expire soon went first
        Assert.Equal(4m, expiry.GetProperty("undated").GetDecimal());

        var history = await Body(await admin.GetAsync($"/api/v1/products/{product}/history"));
        Assert.Contains(history.GetProperty("items").GetProperty("items").EnumerateArray(), h => h.GetProperty("type").GetString() == "donated");

        var pdf = await admin.GetAsync($"/api/v1/donations/{donation.GetProperty("id").GetInt32()}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        var cancelled = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/donations/{donation.GetProperty("id").GetInt32()}/cancel", new { reason = "entered twice" }));
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal("cancelled", (await Body(cancelled)).GetProperty("status").GetString());
        Assert.Equal(10m, await StockAsync(admin, product));
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/donations/{donation.GetProperty("id").GetInt32()}/cancel", new { reason = "x" })),
            HttpStatusCode.BadRequest, "already_cancelled");

        var list = await Body(await admin.GetAsync($"/api/v1/donations?from={Day(0)}&to={Day(0)}"));
        Assert.Contains(list.EnumerateArray(), d => d.GetProperty("id").GetInt32() == donation.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task More_than_is_in_stock_an_empty_donation_and_a_missing_permission_are_refused()
    {
        var admin = await Admin();
        var product = await ProductAsync(admin, stock: 3m);

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/donations", new { lines = new[] { new { productId = product, quantity = 5m } } })),
            HttpStatusCode.BadRequest, "insufficient_stock");
        Assert.Equal(3m, await StockAsync(admin, product)); // nothing left stock
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/donations", new { lines = Array.Empty<object>() }))).StatusCode);

        var cashier = await Cashier();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cashier.SendAsync(Json(HttpMethod.Post, "/api/v1/donations", new { lines = new[] { new { productId = product, quantity = 1m } } }))).StatusCode);
    }
}
