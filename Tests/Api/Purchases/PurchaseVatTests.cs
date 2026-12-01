using System.Net;
using System.Text.Json;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Xunit;

namespace Tests.Api.Purchases;

/// <summary>
/// Input VAT on purchases for a VAT-registered shop: VAT added on top of the costs is owed to the supplier, VAT inside the costs
/// leaves the total alone, each line follows its product's VAT after its share of the discount, and the cost price is kept
/// before VAT. The shop is registered only for the length of each test.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PurchaseVatTests : CatalogApiTestBase
{
    public PurchaseVatTests(ApiFactory factory) : base(factory)
    {
    }

    private async Task SetRegisteredAsync(bool registered)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var settings = await db.StoreSettings.OrderBy(s => s.Id).FirstAsync();
        settings.VatRegistered = registered;
        settings.VatRatePercent = 11m;
        await db.SaveChangesAsync();
    }

    private sealed class Undo(Func<Task> undo) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await undo();
    }

    private async Task<IAsyncDisposable> RegisteredForVat()
    {
        await SetRegisteredAsync(true);
        return new Undo(() => SetRegisteredAsync(false));
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..22];

    private static async Task<int> CreateSupplierAsync(HttpClient admin, string? vatNumber)
    {
        var currencyId = (await Body(await admin.GetAsync("/api/v1/suppliers/options"))).GetProperty("defaultCurrencyId").GetInt32();
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/suppliers", new Dictionary<string, object?>
        {
            ["name"] = Unique("VatSup"),
            ["currencyId"] = currencyId,
            ["discountRate"] = 0,
            ["isActive"] = true,
            ["vatNumber"] = vatNumber,
        }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateProductAsync(HttpClient admin, int supplierId, string? vatTreatment = null, decimal cost = 4m)
    {
        var lookups = await Body(await admin.GetAsync("/api/v1/products/lookups"));
        var standardCategory = lookups.GetProperty("categories").EnumerateArray().First(c => c.GetProperty("vatTreatment").GetString() == "Standard");
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/products", new Dictionary<string, object?>
        {
            ["name"] = Unique("VatProd"),
            ["barcode"] = "V" + Guid.NewGuid().ToString("N")[..12],
            ["categoryId"] = standardCategory.GetProperty("id").GetInt32(),
            ["supplierId"] = supplierId,
            ["currencyId"] = 0,
            ["purchasePrice"] = cost,
            ["sellingPrice"] = 20m,
            ["stockQuantity"] = 0m,
            ["minStockLevel"] = 0m,
            ["isActive"] = true,
            ["unit"] = "piece",
            ["vatTreatment"] = vatTreatment,
        }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> Buy(HttpClient admin, int supplierId, object[] lines, string vatMode, decimal discountPercent = 0)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/purchases", new
        {
            supplierId,
            discountPercent,
            amountPaid = 0m,
            vatMode,
            lines,
        }));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static object Line(int productId, decimal quantity, decimal unitCost) => new { productId, quantity, unitCost, updateCostPrice = true };

    private static async Task<decimal> BalanceAsync(HttpClient client, int supplierId)
        => (await Body(await client.GetAsync($"/api/v1/suppliers/{supplierId}"))).GetProperty("balance").GetDecimal();

    private static async Task<decimal> CostAsync(HttpClient client, int productId)
        => (await Body(await client.GetAsync($"/api/v1/products/{productId}"))).GetProperty("purchasePrice").GetDecimal();

    [Fact]
    public async Task Vat_added_on_top_is_owed_to_the_supplier_and_leaves_exempt_lines_and_the_cost_price_out()
    {
        var admin = await Admin();
        var supplier = await CreateSupplierAsync(admin, "300400-601");
        var taxed = await CreateProductAsync(admin, supplier);
        var exempt = await CreateProductAsync(admin, supplier, vatTreatment: "Exempt");

        JsonElement purchase;
        await using (await RegisteredForVat())
            purchase = await Buy(admin, supplier, [Line(taxed, 10, 4m), Line(exempt, 1, 10m)], "Added", discountPercent: 10);

        // 40.00 + 10.00 = 50.00, 10% off = 5.00 (4.00 off the taxed line), 11% VAT on 36.00 = 3.96 added on top.
        Assert.Equal("Added", purchase.GetProperty("vatMode").GetString());
        Assert.Equal(3.96m, purchase.GetProperty("vatAmount").GetDecimal());
        Assert.Equal(48.96m, purchase.GetProperty("total").GetDecimal());
        Assert.Equal(48.96m, await BalanceAsync(admin, supplier));
        Assert.Equal("300400-601", purchase.GetProperty("vatNumber").GetString());

        var items = purchase.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3.96m, items[0].GetProperty("vatAmount").GetDecimal());
        Assert.Equal("E", items[1].GetProperty("vatMark").GetString());
        Assert.Equal(4m, await CostAsync(admin, taxed)); // the cost typed was already before VAT
    }

    [Fact]
    public async Task Vat_inside_the_costs_leaves_the_total_alone_and_the_cost_price_is_kept_before_vat()
    {
        var admin = await Admin();
        var supplier = await CreateSupplierAsync(admin, "300400-602");
        var product = await CreateProductAsync(admin, supplier);

        JsonElement purchase;
        await using (await RegisteredForVat())
            purchase = await Buy(admin, supplier, [Line(product, 2, 11.10m)], "Included");

        Assert.Equal(22.20m, purchase.GetProperty("total").GetDecimal());
        Assert.Equal(2.20m, purchase.GetProperty("vatAmount").GetDecimal()); // 22.20 x 11 / 111
        Assert.Equal(22.20m, await BalanceAsync(admin, supplier));
        Assert.Equal(10m, await CostAsync(admin, product)); // 11.10 / 1.11
    }

    [Fact]
    public async Task A_shop_that_is_not_registered_records_no_vat_whatever_the_form_sent()
    {
        var admin = await Admin();
        var supplier = await CreateSupplierAsync(admin, "300400-603");
        var product = await CreateProductAsync(admin, supplier);

        var purchase = await Buy(admin, supplier, [Line(product, 10, 4m)], "Added");

        Assert.Equal("None", purchase.GetProperty("vatMode").GetString());
        Assert.Equal(0m, purchase.GetProperty("vatAmount").GetDecimal());
        Assert.Equal(40m, purchase.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task A_suppliers_vat_number_is_saved_and_shown()
    {
        var admin = await Admin();
        var supplier = await CreateSupplierAsync(admin, " 300400-604 ");

        Assert.Equal("300400-604", (await Body(await admin.GetAsync($"/api/v1/suppliers/{supplier}"))).GetProperty("vatNumber").GetString());
    }

    [Fact]
    public async Task The_session_tells_screens_whether_the_shop_is_vat_registered()
    {
        var admin = await Admin();

        Assert.False((await Body(await admin.GetAsync("/api/v1/session"))).GetProperty("vat").GetProperty("registered").GetBoolean());
        await using (await RegisteredForVat())
        {
            var vat = (await Body(await admin.GetAsync("/api/v1/session"))).GetProperty("vat");
            Assert.True(vat.GetProperty("registered").GetBoolean());
            Assert.Equal(11m, vat.GetProperty("ratePercent").GetDecimal());
        }
    }
}
