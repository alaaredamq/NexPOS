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

            // The Ministry's form, whole LBP at each document's own day's rate (saved with it: 89,500 for USD). Each box is a rounded sum,
            // so the difference of two boxes may be one pound off the rounded difference.
            decimal Box(string name) => after.GetProperty("form").GetProperty(name).GetDecimal() - before.GetProperty("form").GetProperty(name).GetDecimal();
            Assert.Equal(saleLbp, Box("box100Vat"));
            Assert.InRange(Box("box100Amount"), Math.Round((standardPaid - saleVat) * 89500m) - 1, Math.Round((standardPaid - saleVat) * 89500m) + 1);
            Assert.InRange(Box("box140Amount"), Math.Round((total - standardPaid) * 89500m) - 1, Math.Round((total - standardPaid) * 89500m) + 1);
            Assert.InRange(Box("box200Amount"), 3_580_000m - 1, 3_580_000m + 1);
            Assert.Equal(393800m, Box("box200Vat"));
            var form = after.GetProperty("form");
            Assert.Equal(form.GetProperty("box100Amount").GetDecimal() + form.GetProperty("box130Amount").GetDecimal() + form.GetProperty("box140Amount").GetDecimal(),
                form.GetProperty("box190Amount").GetDecimal());
            Assert.Equal(form.GetProperty("box190Vat").GetDecimal(), form.GetProperty("box300").GetDecimal());
            Assert.Equal(form.GetProperty("box250Vat").GetDecimal(), form.GetProperty("box330").GetDecimal());
            var net = form.GetProperty("box300").GetDecimal() - form.GetProperty("box310").GetDecimal() - form.GetProperty("box330").GetDecimal();
            Assert.Equal(Math.Max(net, 0), form.GetProperty("box340").GetDecimal());
            Assert.Equal(Math.Max(-net, 0), form.GetProperty("box350").GetDecimal());
            Assert.Equal(0, form.GetProperty("withoutLbp").GetInt32());

            var csv = await admin.GetAsync($"/api/v1/reports/vat.csv?from={Today}&to={Today}");
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
            var text = await csv.Content.ReadAsStringAsync();
            Assert.Contains("\"VAT due, LBP\"", text);
            Assert.Contains("\"Purchase\"", text);
            Assert.Contains("\"340\",\"Net VAT to pay\"", text);
        }
        finally
        {
            await SetAsync(registered: false, exempt: null);
        }
    }

    /// <summary>
    /// A filed period with more VAT paid than collected hands its credit (box 350) to the next period's box 310, which the next filing
    /// keeps. The first filing in the app takes the credit the owner types. 2001 holds no documents, so only the credit moves.
    /// </summary>
    [Fact]
    public async Task A_filed_credit_is_carried_into_the_next_period()
    {
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);
        var filed = new List<int>();
        try
        {
            var negative = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2001-01-01", to = "2001-01-31", carriedInLbp = -1m }));
            Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

            var january = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2001-01-01", to = "2001-01-31", carriedInLbp = 500_000m }));
            Assert.True(january.StatusCode == HttpStatusCode.OK, await january.Content.ReadAsStringAsync());
            var jan = await Body(january);
            filed.Add(jan.GetProperty("id").GetInt32());
            Assert.Equal(500_000m, jan.GetProperty("carriedInLbp").GetDecimal());
            Assert.Equal(-500_000m, jan.GetProperty("vatDueLbp").GetDecimal());

            var next = (await Body(await admin.GetAsync("/api/v1/reports/vat?from=2001-02-01&to=2001-02-28"))).GetProperty("form");
            Assert.Equal(500_000m, next.GetProperty("box310").GetDecimal());
            Assert.Equal(500_000m, next.GetProperty("box350").GetDecimal());
            Assert.Equal(0m, next.GetProperty("box340").GetDecimal());
            Assert.Equal("2001-01-01", next.GetProperty("carriedInFrom").GetString());
            Assert.False(next.GetProperty("filed").GetBoolean());

            // Filed without a figure: it takes what January handed on.
            var february = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2001-02-01", to = "2001-02-28" }));
            Assert.True(february.StatusCode == HttpStatusCode.OK, await february.Content.ReadAsStringAsync());
            var feb = await Body(february);
            filed.Add(feb.GetProperty("id").GetInt32());
            Assert.Equal(500_000m, feb.GetProperty("carriedInLbp").GetDecimal());

            var asFiled = (await Body(await admin.GetAsync("/api/v1/reports/vat?from=2001-02-01&to=2001-02-28"))).GetProperty("form");
            Assert.True(asFiled.GetProperty("filed").GetBoolean());
            Assert.Equal(500_000m, asFiled.GetProperty("box310").GetDecimal());

            var csv = await (await admin.GetAsync("/api/v1/reports/vat.csv?from=2001-03-01&to=2001-03-31")).Content.ReadAsStringAsync();
            Assert.Contains("\"310\",\"Less: credit carried over from the previous period\",\"500000\"", csv);
        }
        finally
        {
            // Only the latest filing can be reopened: newest first.
            foreach (var id in Enumerable.Reverse(filed))
                await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/reports/vat/filings/{id}/reopen", new { reason = "test cleanup" }));
        }
    }

    [Fact]
    public async Task A_backwards_range_is_refused()
    {
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);

        var response = await admin.GetAsync("/api/v1/reports/vat?from=2026-10-31&to=2026-10-01");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_declaration_prints_as_an_a4_worksheet()
    {
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);

        var pdf = await admin.GetAsync($"/api/v1/reports/vat/form.pdf?from={Today}&to={Today}");

        Assert.True(pdf.StatusCode == HttpStatusCode.OK, await pdf.Content.ReadAsStringAsync());
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/v1/reports/vat/form.pdf?from={Today}&to=2000-01-01")).StatusCode);
    }

    [Fact]
    public async Task The_registration_threshold_counts_a_years_sales_in_pounds()
    {
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);
        await SetAsync(registered: false, exempt: null);

        var status = await Body(await admin.GetAsync("/api/v1/reports/vat/threshold"));

        Assert.False(status.GetProperty("registered").GetBoolean());
        Assert.Equal(5_000_000_000m, status.GetProperty("thresholdLbp").GetDecimal());
        Assert.True(status.GetProperty("turnoverLbp").GetDecimal() > 0); // the shared database has sales
        Assert.Equal(DateTime.Now.ToString("yyyy-MM-dd"), status.GetProperty("to").GetString());
        Assert.Equal(DateTime.Now.AddDays(1).AddYears(-1).ToString("yyyy-MM-dd"), status.GetProperty("from").GetString());
    }

    [Theory]
    [InlineData(false, 3_000_000_000, "ok")]
    [InlineData(false, 4_000_000_000, "near")]
    [InlineData(false, 5_000_000_001, "over")]
    [InlineData(true, 9_000_000_000, "ok")]
    public void The_warning_starts_at_80_percent_for_a_shop_that_is_not_registered(bool registered, long turnover, string level)
        => Assert.Equal(level, new Application.Services.Vat.VatThresholdStatus(registered, turnover, 5_000_000_000m, default, default, 0).Level);
}
