using System.Net;
using System.Text.Json;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Pos;

/// <summary>
/// VAT at the till for a VAT-registered shop: prices include VAT, so the total is untouched and the receipt records the VAT inside it - line
/// by line after the discount, exempt products left out, and in Lebanese pounds. The shop is registered only for the length of each test.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PosVatTests
{
    private const int Usd = 1, Cash = 1;
    private const int StandardProduct = 37, ExemptProduct = 38;

    private readonly ApiFactory _factory;

    public PosVatTests(ApiFactory factory) => _factory = factory;

    /// <summary>Registers the shop for VAT at 11% and makes <see cref="ExemptProduct"/> exempt; undone when disposed.</summary>
    private async Task<IAsyncDisposable> RegisteredForVat()
    {
        await SetAsync(registered: true, exempt: Core.Enum.VatTreatment.Exempt);
        return new Undo(() => SetAsync(registered: false, exempt: null));
    }

    private async Task SetAsync(bool registered, Core.Enum.VatTreatment? exempt)
    {
        using var scope = Selling(_factory).Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var settings = await db.StoreSettings.OrderBy(s => s.Id).FirstAsync();
        settings.VatRegistered = registered;
        settings.VatRatePercent = 11m;
        var product = await db.Products.FirstAsync(p => p.Id == ExemptProduct);
        product.VatTreatment = exempt;
        await db.SaveChangesAsync();
    }

    private sealed class Undo(Func<Task> undo) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await undo();
    }

    private static async Task<JsonElement> Sold(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task A_registered_shop_records_the_vat_inside_the_total_after_the_discount_without_the_exempt_line()
    {
        var (till, _) = await Cashier(Selling(_factory));
        var cart = Cart(Usd, [Line(StandardProduct, quantity: 2), Line(ExemptProduct)], discountPercentage: 10m);
        var priced = await Price(till, cart);
        var standard = priced.GetProperty("lines")[0].GetProperty("lineTotal").GetDecimal();
        var exempt = priced.GetProperty("lines")[1].GetProperty("lineTotal").GetDecimal();
        var total = priced.GetProperty("total").GetDecimal();

        JsonElement sale;
        await using (await RegisteredForVat())
            sale = await Sold(await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash))));

        // The customer pays what the till priced: VAT is inside it, not added on top.
        Assert.Equal(total, sale.GetProperty("total").GetDecimal());

        var discount = standard + exempt - total;
        var standardPaid = standard - Math.Round(discount * standard / (standard + exempt), 2, MidpointRounding.AwayFromZero);
        var expectedVat = Math.Round(standardPaid * 0.11m / 1.11m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(expectedVat, sale.GetProperty("taxAmount").GetDecimal());

        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);
        var receipt = await Body(await admin.GetAsync($"/api/v1/receipts/{sale.GetProperty("receiptId").GetInt32()}"));
        var vat = receipt.GetProperty("vat");
        Assert.Equal(expectedVat, vat.GetProperty("vat").GetDecimal());
        Assert.Equal(total - expectedVat, vat.GetProperty("totalExcludingVat").GetDecimal());
        Assert.Equal(11m, vat.GetProperty("ratePercent").GetDecimal());
        Assert.Equal(Math.Round(expectedVat * 89500m, 0, MidpointRounding.AwayFromZero), vat.GetProperty("vatLbp").GetDecimal());
        Assert.True(vat.GetProperty("hasExempt").GetBoolean());
        Assert.Equal(0m, receipt.GetProperty("adjustment").GetDecimal()); // VAT inside the total is not a cash-rounding difference

        var lines = receipt.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(JsonValueKind.Null, lines[0].GetProperty("vatMark").ValueKind);
        Assert.Equal("E", lines[1].GetProperty("vatMark").GetString());
        Assert.Equal(0m, lines[1].GetProperty("taxAmount").GetDecimal());
    }

    [Fact]
    public async Task A_shop_that_is_not_registered_records_no_vat()
    {
        var (till, _) = await Cashier(Selling(_factory));
        var cart = Cart(Usd, [Line(StandardProduct)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();

        var sale = await Sold(await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash))));

        Assert.Equal(0m, sale.GetProperty("taxAmount").GetDecimal());
        var (admin, _) = await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin);
        var receipt = await Body(await admin.GetAsync($"/api/v1/receipts/{sale.GetProperty("receiptId").GetInt32()}"));
        Assert.False(receipt.TryGetProperty("vat", out var vat) && vat.ValueKind == JsonValueKind.Object);
    }
}
