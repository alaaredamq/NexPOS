using System.Net;
using System.Text.Json;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Receipts;

/// <summary>
/// Returns (credit notes) and the VAT filing lock. A return is dated today and gives back each line's share of what was really paid and of
/// its VAT, so returning a whole sale in steps gives back exactly what it took. A filed period cannot change: its sales are returned,
/// never voided. Every filing a test makes is reopened before it ends, so the shared database is never left locked.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class CreditNotesApiTests
{
    private const int Usd = 1, Cash = 1;
    private const int StandardProduct = 39, ExemptProduct = 40;

    private readonly ApiFactory _factory;

    public CreditNotesApiTests(ApiFactory factory) => _factory = factory;

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    private async Task SetVatAsync(bool registered)
    {
        using var scope = Selling(_factory).Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var settings = await db.StoreSettings.OrderBy(s => s.Id).FirstAsync();
        settings.VatRegistered = registered;
        settings.VatRatePercent = 11m;
        (await db.Products.FirstAsync(p => p.Id == ExemptProduct)).VatTreatment = registered ? Core.Enum.VatTreatment.Exempt : null;
        await db.SaveChangesAsync();
    }

    private async Task<HttpClient> AdminAsync() => (await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin)).Browser;

    /// <summary>A sale of 3 standard + 1 exempt with 10% off; returns the checkout body.</summary>
    private static async Task<JsonElement> SellAsync(HttpClient admin)
    {
        var cart = Cart(Usd, [Line(StandardProduct, quantity: 3), Line(ExemptProduct)], discountPercentage: 10m);
        var total = (await Price(admin, cart)).GetProperty("total").GetDecimal();
        var sold = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
        return await Body(sold);
    }

    private static int ReceiptIdOf(JsonElement sale) => sale.GetProperty("receiptId").GetInt32();

    private static async Task<JsonElement> ReturnsOf(HttpClient admin, int receiptId)
    {
        var response = await admin.GetAsync($"/api/v1/credit-notes/receipt/{receiptId}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await Body(response);
    }

    /// <summary>The receipt's row in the receipts list, looked up within the local days given.</summary>
    private static async Task<JsonElement> ListRowAsync(HttpClient admin, int receiptId, string from, string to)
    {
        var page = await Body(await admin.GetAsync($"/api/v1/receipts?from={from}&to={to}&pageSize=100"));
        return page.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("id").GetInt32() == receiptId);
    }

    private static string? VoidBlockerOf(JsonElement row)
        => row.TryGetProperty("voidBlocker", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;

    private static HttpRequestMessage Return(int receiptId, object[] lines, string refund = "other", string reason = "Customer changed mind")
        => Json(HttpMethod.Post, "/api/v1/credit-notes", new { receiptId, lines, refundMethod = refund, reason });

    private static object ReturnLine(int receiptItemId, decimal quantity, bool restock = true) => new { receiptItemId, quantity, restock };

    private static async Task<JsonElement> VatAsync(HttpClient admin) => await Body(await admin.GetAsync($"/api/v1/reports/vat?from={Today}&to={Today}"));

    private static async Task<JsonElement> SalesReportAsync(HttpClient admin) => await Body(await admin.GetAsync($"/api/v1/reports/sales?from={Today}&to={Today}"));

    private static decimal UsdVat(JsonElement rows)
        => rows.EnumerateArray().Where(r => r.GetProperty("currencyCode").GetString() == "USD").Sum(r => r.GetProperty("vat").GetDecimal());

    [Fact]
    public async Task A_sale_returned_in_two_steps_gives_back_exactly_what_it_took_and_lowers_todays_vat()
    {
        var admin = await AdminAsync();
        await SetVatAsync(registered: true);
        try
        {
            var sale = await SellAsync(admin);
            var receiptId = ReceiptIdOf(sale);
            var total = sale.GetProperty("total").GetDecimal();
            var saleVat = sale.GetProperty("taxAmount").GetDecimal();
            var vatBefore = await VatAsync(admin);
            var salesBefore = await SalesReportAsync(admin);
            var stockBefore = await StockOf(admin, StandardProduct);

            var view = await ReturnsOf(admin, receiptId);
            Assert.Null(view.GetProperty("returnBlocker").GetString());
            Assert.Null(view.GetProperty("voidBlocker").GetString());
            var lines = view.GetProperty("lines").EnumerateArray().ToList();
            var standard = lines.Single(l => l.GetProperty("productId").GetInt32() == StandardProduct);
            var exempt = lines.Single(l => l.GetProperty("productId").GetInt32() == ExemptProduct);
            Assert.Equal(total, lines.Sum(l => l.GetProperty("paid").GetDecimal()));

            // First: one of the three standard units, back on the shelf.
            var first = await admin.SendAsync(Return(receiptId, [ReturnLine(standard.GetProperty("receiptItemId").GetInt32(), 1)]));
            Assert.True(first.StatusCode == HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
            var firstNote = await Body(first);
            Assert.StartsWith("CN-", firstNote.GetProperty("number").GetString());
            Assert.Equal(Math.Round(standard.GetProperty("paid").GetDecimal() / 3, 2, MidpointRounding.AwayFromZero), firstNote.GetProperty("total").GetDecimal());
            Assert.Equal(stockBefore + 1, await StockOf(admin, StandardProduct));

            // Too many: only two are left.
            await AssertProblem(await admin.SendAsync(Return(receiptId, [ReturnLine(standard.GetProperty("receiptItemId").GetInt32(), 3)])),
                HttpStatusCode.Conflict, "quantity_exceeds_left");
            // A walk-in sale has no account to put the money on.
            await AssertProblem(await admin.SendAsync(Return(receiptId, [ReturnLine(exempt.GetProperty("receiptItemId").GetInt32(), 1)], refund: "account")),
                HttpStatusCode.BadRequest, "account_needs_customer");

            // Then everything left; the exempt one was damaged and is not restocked.
            var second = await admin.SendAsync(Return(receiptId,
            [
                ReturnLine(standard.GetProperty("receiptItemId").GetInt32(), 2),
                ReturnLine(exempt.GetProperty("receiptItemId").GetInt32(), 1, restock: false),
            ]));
            Assert.True(second.StatusCode == HttpStatusCode.Created, await second.Content.ReadAsStringAsync());
            var secondNote = await Body(second);
            Assert.Equal(stockBefore + 3, await StockOf(admin, StandardProduct));

            Assert.Equal(total, firstNote.GetProperty("total").GetDecimal() + secondNote.GetProperty("total").GetDecimal());

            // The sales report takes the returns off today's sales (the orders stay counted): gross unchanged, net and the day lower by the refund.
            var salesAfter = await SalesReportAsync(admin);
            Assert.Equal(salesBefore.GetProperty("grossSales").GetDecimal(), salesAfter.GetProperty("grossSales").GetDecimal());
            Assert.Equal(salesBefore.GetProperty("returns").GetDecimal() + total, salesAfter.GetProperty("returns").GetDecimal());
            Assert.Equal(salesBefore.GetProperty("totalSales").GetDecimal() - total, salesAfter.GetProperty("totalSales").GetDecimal());
            Assert.Equal(salesBefore.GetProperty("totalOrders").GetInt32(), salesAfter.GetProperty("totalOrders").GetInt32());
            Assert.Equal(salesBefore.GetProperty("totalItemsSold").GetDecimal() - 4, salesAfter.GetProperty("totalItemsSold").GetDecimal());
            var today = salesAfter.GetProperty("daily").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Today);
            Assert.Equal(salesAfter.GetProperty("returns").GetDecimal(), today.GetProperty("returns").GetDecimal());
            var summary = await Body(await admin.GetAsync("/api/v1/reports/summary"));
            Assert.Equal(salesAfter.GetProperty("totalSales").GetDecimal(), summary.GetProperty("today").GetProperty("sales").GetDecimal());

            // The paper of the return: an A4 PDF, and the receipt printer (which hands back the PDF link when it is unavailable).
            var noteId = secondNote.GetProperty("id").GetInt32();
            var pdf = await admin.GetAsync($"/api/v1/credit-notes/{noteId}/pdf");
            Assert.True(pdf.StatusCode == HttpStatusCode.OK, await pdf.Content.ReadAsStringAsync());
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
            Assert.Equal($"CreditNote-{secondNote.GetProperty("number").GetString()}.pdf", pdf.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            var print = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/credit-notes/{noteId}/print"));
            Assert.Equal(HttpStatusCode.OK, print.StatusCode);
            Assert.Equal($"/api/v1/credit-notes/{noteId}/pdf", (await Body(print)).GetProperty("pdfUrl").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/credit-notes/999999/pdf")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/credit-notes/999999/print"))).StatusCode);
            Assert.Equal(saleVat, firstNote.GetProperty("taxAmount").GetDecimal() + secondNote.GetProperty("taxAmount").GetDecimal());

            // Nothing left to return, and a returned sale cannot be voided (it would pay back twice).
            view = await ReturnsOf(admin, receiptId);
            Assert.Equal("nothing_left", view.GetProperty("returnBlocker").GetString());
            Assert.Equal("sale_has_returns", view.GetProperty("voidBlocker").GetString());
            Assert.Equal(2, view.GetProperty("creditNotes").GetArrayLength());
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{receiptId}/void", new { reason = "test" })),
                HttpStatusCode.Conflict, "sale_has_returns");
            // The receipts list says so too, so it offers no void button on the row.
            Assert.Equal("sale_has_returns", VoidBlockerOf(await ListRowAsync(admin, receiptId, Today, Today)));

            // The VAT return: today's returns give back the sale's VAT, in LBP exactly what the sale declared.
            var vatAfter = await VatAsync(admin);
            Assert.Equal(-saleVat, UsdVat(vatAfter.GetProperty("returns")) - UsdVat(vatBefore.GetProperty("returns")));
            var saleLbp = Math.Round(saleVat * 89500m, 0, MidpointRounding.AwayFromZero);
            Assert.Equal(-saleLbp, vatAfter.GetProperty("returnsVatLbp").GetDecimal() - vatBefore.GetProperty("returnsVatLbp").GetDecimal());
            Assert.Equal(vatAfter.GetProperty("salesVatLbp").GetDecimal() + vatAfter.GetProperty("returnsVatLbp").GetDecimal(),
                vatAfter.GetProperty("outputVatLbp").GetDecimal());

            // Listed and readable.
            var list = await Body(await admin.GetAsync($"/api/v1/credit-notes?from={Today}&to={Today}&pageSize=200"));
            Assert.Contains(list.GetProperty("items").EnumerateArray(), n => n.GetProperty("id").GetInt32() == secondNote.GetProperty("id").GetInt32());
            var one = await Body(await admin.GetAsync($"/api/v1/credit-notes/{secondNote.GetProperty("id").GetInt32()}"));
            Assert.Equal(2, one.GetProperty("items").GetArrayLength());
            Assert.Contains(one.GetProperty("items").EnumerateArray(), i => !i.GetProperty("restocked").GetBoolean());
        }
        finally
        {
            await SetVatAsync(registered: false);
        }
    }

    [Fact]
    public async Task A_cash_refund_comes_out_of_the_open_drawer()
    {
        var admin = await AdminAsync();
        var sale = await SellAsync(admin);
        var receiptId = ReceiptIdOf(sale);
        var line = (await ReturnsOf(admin, receiptId)).GetProperty("lines")[1];

        await CloseDrawerAsync(admin);
        await AssertProblem(await admin.SendAsync(Return(receiptId, [ReturnLine(line.GetProperty("receiptItemId").GetInt32(), 1)], refund: "cash")),
            HttpStatusCode.Conflict, "drawer_not_open");

        Assert.Equal(HttpStatusCode.Created, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/cash-drawer/open", new { openingCash = 100m }))).StatusCode);
        try
        {
            var expected = (await CurrentDrawerAsync(admin))!.Value.GetProperty("expectedCash").GetDecimal();
            var refunded = await admin.SendAsync(Return(receiptId, [ReturnLine(line.GetProperty("receiptItemId").GetInt32(), 1)], refund: "cash"));
            Assert.True(refunded.StatusCode == HttpStatusCode.Created, await refunded.Content.ReadAsStringAsync());
            var note = await Body(refunded);
            Assert.Equal("cash", note.GetProperty("refundMethod").GetString());

            var drawer = (await CurrentDrawerAsync(admin))!.Value;
            Assert.Equal(expected - note.GetProperty("total").GetDecimal(), drawer.GetProperty("expectedCash").GetDecimal());
            Assert.Contains(drawer.GetProperty("cashDrops").EnumerateArray(), d => d.GetProperty("reason").GetString() == $"Refund {note.GetProperty("number").GetString()}");
        }
        finally
        {
            await CloseDrawerAsync(admin);
        }
    }

    [Fact]
    public async Task A_filed_period_locks_its_sales_purchases_and_expenses_until_it_is_reopened()
    {
        var admin = await AdminAsync();
        await SetVatAsync(registered: true);
        int? filingId = null;
        try
        {
            // Two sales moved back into 1999, before the period about to be filed (filing locks every day up to its end).
            var returned = ReceiptIdOf(await SellAsync(admin));
            var voided = ReceiptIdOf(await SellAsync(admin));
            using (var scope = Selling(_factory).Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
                foreach (var r in await db.Receipts.Where(r => r.Id == returned || r.Id == voided).ToListAsync())
                    r.ReceiptDate = new DateTime(1999, 12, 30, 10, 0, 0, DateTimeKind.Utc);
                await db.SaveChangesAsync();
            }

            // A period that is not over cannot be filed; a backwards one neither.
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = Today, to = Today })),
                HttpStatusCode.BadRequest, "period_not_over");
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2000-01-31", to = "2000-01-01" })),
                HttpStatusCode.BadRequest, "bad_period");

            var filed = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2000-01-01", to = "2000-01-31", reference = "MOF-1" }));
            Assert.True(filed.StatusCode == HttpStatusCode.OK, await filed.Content.ReadAsStringAsync());
            filingId = (await Body(filed)).GetProperty("id").GetInt32();
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2000-01-15", to = "2000-02-28" })),
                HttpStatusCode.Conflict, "overlaps_filed");
            Assert.Equal("2000-01-31", (await VatAsync(admin)).GetProperty("filedThrough").GetString());

            // The sale cannot be voided any more: it is returned instead, dated today.
            var view = await ReturnsOf(admin, voided);
            Assert.Equal("period_filed", view.GetProperty("voidBlocker").GetString());
            Assert.Equal("2000-01-31", view.GetProperty("filedThrough").GetString());
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{voided}/void", new { reason = "test" })),
                HttpStatusCode.Conflict, "period_filed");
            Assert.Equal("period_filed", VoidBlockerOf(await ListRowAsync(admin, voided, "1999-12-29", "1999-12-31")));
            var line = (await ReturnsOf(admin, returned)).GetProperty("lines")[0];
            var credit = await admin.SendAsync(Return(returned, [ReturnLine(line.GetProperty("receiptItemId").GetInt32(), 1)]));
            Assert.True(credit.StatusCode == HttpStatusCode.Created, await credit.Content.ReadAsStringAsync());

            // An expense with VAT cannot land in the filed period; one without VAT can (it is not in the return).
            var currencyId = (await Body(await admin.GetAsync("/api/v1/expenses/options"))).GetProperty("currencies")[0].GetProperty("id").GetInt32();
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses",
                    new { expenseDate = "2000-01-10", category = "Rent", amount = 111m, vatAmount = 11m, currencyId, paidFrom = "other" })),
                HttpStatusCode.Conflict, "period_filed");
            var plain = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses",
                new { expenseDate = "2000-01-10", category = "Rent", amount = 100m, vatAmount = 0m, currencyId, paidFrom = "other" }));
            Assert.True(plain.StatusCode == HttpStatusCode.Created, await plain.Content.ReadAsStringAsync());

            // Reopened (with a reason, kept): the sale can be voided again.
            await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/reports/vat/filings/{filingId}/reopen", new { reason = " " })),
                HttpStatusCode.BadRequest, "validation_failed");
            var reopened = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/reports/vat/filings/{filingId}/reopen", new { reason = "Corrected a purchase" }));
            Assert.True(reopened.StatusCode == HttpStatusCode.OK, await reopened.Content.ReadAsStringAsync());
            filingId = null;
            var filings = await Body(await admin.GetAsync("/api/v1/reports/vat/filings"));
            Assert.Contains(filings.EnumerateArray(), f => f.GetProperty("reopenReason").GetString() == "Corrected a purchase");
            Assert.Null(VoidBlockerOf(await ListRowAsync(admin, voided, "1999-12-29", "1999-12-31")));
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{voided}/void", new { reason = "test" }))).StatusCode);
        }
        finally
        {
            if (filingId is { } id)
                await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/reports/vat/filings/{id}/reopen", new { reason = "test cleanup" }));
            await SetVatAsync(registered: false);
        }
    }

    [Fact]
    public async Task A_cashier_cannot_file_a_vat_period()
    {
        var (cashier, _) = await Cashier(Selling(_factory));

        var response = await cashier.SendAsync(Json(HttpMethod.Post, "/api/v1/reports/vat/filings", new { from = "2000-01-01", to = "2000-01-31" }));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static async Task<JsonElement?> CurrentDrawerAsync(HttpClient client)
    {
        var current = (await Body(await client.GetAsync("/api/v1/cash-drawer/current"))).GetProperty("session");
        return current.ValueKind == JsonValueKind.Null ? null : current;
    }

    private static async Task CloseDrawerAsync(HttpClient admin)
    {
        if (await CurrentDrawerAsync(admin) is { } open)
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/cash-drawer/sessions/{open.GetProperty("id").GetInt32()}/close", new { actualCash = 0m }))).StatusCode);
    }
}
