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
/// The VAT return: output VAT from the period's sales minus input VAT from its purchases, split standard / zero-rated / exempt, in LBP
/// from what each document saved. Other tests add VAT sales to the shared database too, so each check compares the return before and
/// after this test's own sale and purchase.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class VatReportApiTests
{
    private const int Usd = 1, Cash = 1;
    private const int StandardProduct = 39, ExemptProduct = 40;

    private readonly ApiFactory _factory;

    public VatReportApiTests(ApiFactory factory) => _factory = factory;

    private async Task SetAsync(bool registered, Core.Enum.VatTreatment? exempt)
    {
        using var scope = Selling(_factory).Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var settings = await db.StoreSettings.OrderBy(s => s.Id).FirstAsync();
        settings.VatRegistered = registered;
        settings.VatRatePercent = 11m;
        (await db.Products.FirstAsync(p => p.Id == ExemptProduct)).VatTreatment = exempt;
        await db.SaveChangesAsync();
    }

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    private static async Task<JsonElement> Report(HttpClient admin)
        => await Body(await admin.GetAsync($"/api/v1/reports/vat?from={Today}&to={Today}"));

    private static JsonElement UsdRow(JsonElement rows) => rows.EnumerateArray().FirstOrDefault(r => r.GetProperty("currencyCode").GetString() == "USD");

    private static decimal Field(JsonElement row, string name) => row.ValueKind == JsonValueKind.Object ? row.GetProperty(name).GetDecimal() : 0m;

    [Fact]
    public async Task The_return_adds_the_periods_sales_vat_and_takes_off_its_purchases_vat()
    {
        var host = Selling(_factory);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var (till, _) = await Cashier(host);
        var before = await Report(admin);

        await SetAsync(registered: true, exempt: Core.Enum.VatTreatment.Exempt);
        try
        {
            // A sale: one standard line and one exempt line, 10% off.
            var cart = Cart(Usd, [Line(StandardProduct, quantity: 2), Line(ExemptProduct)], discountPercentage: 10m);
            var priced = await Price(till, cart);
            var standardGross = priced.GetProperty("lines")[0].GetProperty("lineTotal").GetDecimal();
            var exemptGross = priced.GetProperty("lines")[1].GetProperty("lineTotal").GetDecimal();
            var total = priced.GetProperty("total").GetDecimal();
            var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash)));
            Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
            var saleVat = (await Body(sold)).GetProperty("taxAmount").GetDecimal();

            // A purchase from a supplier with no VAT number: 10 x 4.00 with 11% added on top = 4.40 VAT.
            var options = await Body(await admin.GetAsync("/api/v1/suppliers/options"));
            var supplier = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/suppliers", new Dictionary<string, object?>
            {
                ["name"] = $"VatRep-{Guid.NewGuid():N}"[..20], ["currencyId"] = options.GetProperty("defaultCurrencyId").GetInt32(), ["isActive"] = true,
            }));
            var supplierId = (await Body(supplier)).GetProperty("id").GetInt32();
            var bought = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/purchases", new
            {
                supplierId, discountPercent = 0m, amountPaid = 0m, vatMode = "Added",
                lines = new[] { new { productId = StandardProduct, quantity = 10m, unitCost = 4m, updateCostPrice = false } },
            }));
            Assert.True(bought.StatusCode == HttpStatusCode.Created, await bought.Content.ReadAsStringAsync());

            var after = await Report(admin);

            var discount = standardGross + exemptGross - total;
            var standardPaid = standardGross - Math.Round(discount * standardGross / (standardGross + exemptGross), 2, MidpointRounding.AwayFromZero);
            var sales = (UsdRow(after.GetProperty("sales")), UsdRow(before.GetProperty("sales")));
            Assert.Equal(saleVat, Field(sales.Item1, "vat") - Field(sales.Item2, "vat"));
            Assert.Equal(standardPaid - saleVat, Field(sales.Item1, "standard") - Field(sales.Item2, "standard"));
            Assert.Equal(total - standardPaid, Field(sales.Item1, "exempt") - Field(sales.Item2, "exempt"));
            Assert.Equal(total, Field(sales.Item1, "total") - Field(sales.Item2, "total"));

            var purchases = (UsdRow(after.GetProperty("purchases")), UsdRow(before.GetProperty("purchases")));
            Assert.Equal(4.40m, Field(purchases.Item1, "vat") - Field(purchases.Item2, "vat"));
            Assert.Equal(40m, Field(purchases.Item1, "standard") - Field(purchases.Item2, "standard"));

            // LBP: what each document saved (USD at 89,500), output minus input.
            var saleLbp = Math.Round(saleVat * 89500m, 0, MidpointRounding.AwayFromZero);
            Assert.Equal(saleLbp, after.GetProperty("outputVatLbp").GetDecimal() - before.GetProperty("outputVatLbp").GetDecimal());
            Assert.Equal(393800m, after.GetProperty("inputVatLbp").GetDecimal() - before.GetProperty("inputVatLbp").GetDecimal());
            Assert.Equal(after.GetProperty("outputVatLbp").GetDecimal() - after.GetProperty("inputVatLbp").GetDecimal(), after.GetProperty("vatDueLbp").GetDecimal());
            Assert.Equal(1, after.GetProperty("purchasesWithoutSupplierVatNumber").GetInt32() - before.GetProperty("purchasesWithoutSupplierVatNumber").GetInt32());

            var csv = await admin.GetAsync($"/api/v1/reports/vat.csv?from={Today}&to={Today}");
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
            var text = await csv.Content.ReadAsStringAsync();
            Assert.Contains("\"VAT due, LBP\"", text);
            Assert.Contains("\"Purchase\"", text);
        }
        finally
        {
            await SetAsync(registered: false, exempt: null);
        }
    }

    [Fact]
    public async Task A_backwards_range_is_refused()
    {
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);

        var response = await admin.GetAsync("/api/v1/reports/vat?from=2026-10-31&to=2026-10-01");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
