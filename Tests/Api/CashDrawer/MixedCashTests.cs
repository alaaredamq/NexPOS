using System.Net;
using System.Text.Json;
using Core.IRepositories.PrinterTransport;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tests.Api.Infrastructure;
using Tests.Api.Pos;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.CashDrawer;

/// <summary>
/// Dollars and pounds in one drawer: a bill paid with both, change in either, the drawer counted in each, and the signal that opens the
/// drawer on cash sales and at no other time.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class MixedCashTests
{
    private const string Base = "/api/v1/cash-drawer";
    private const int Usd = 1, Eur = 2, Lbp = 3, Cash = 1, Card = 2;

    /// <summary>Product 48 costs 3.20 USD, 286,400 LBP at the demo shop's 89,500.</summary>
    private const int Batteries = 48;

    private readonly ApiFactory _factory;

    public MixedCashTests(ApiFactory factory) => _factory = factory;

    private static object Notes(int currencyId, decimal received, decimal change = 0) => new { currencyId, received, change };

    private static async Task<HttpResponseMessage> Sell(HttpClient browser, int quantity, object[]? cash = null, int currency = Usd, int method = Cash,
        bool print = false, int? customerId = null, decimal? paidNow = null, string? key = null)
    {
        var cart = Cart(currency, [Line(Batteries, quantity)]);
        var total = (await Price(browser, cart)).GetProperty("total").GetDecimal();
        return await browser.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", new
        {
            idempotencyKey = key ?? Guid.NewGuid().ToString("N"), cart, paymentMethodId = method, totalAmount = total, printReceipt = print, cash,
            customerId, addToDebt = paidNow is not null, paidNow, allowInsufficientStock = true,
        }));
    }

    private static async Task<JsonElement> Ok(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await Body(response);
    }

    private static async Task<HttpClient> FreshAdmin(WebApplicationFactory<Program> host)
    {
        var admin = (await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin)).Browser;
        var current = await Body(await admin.GetAsync($"{Base}/current"));
        if (current.GetProperty("status").GetProperty("isOpen").GetBoolean())
            await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Base}/sessions/{current.GetProperty("session").GetProperty("id").GetInt32()}/close", new { actualCash = 0 })));
        return admin;
    }

    private static JsonElement In(JsonElement session, int currencyId)
        => session.GetProperty("cash").EnumerateArray().Single(c => c.GetProperty("currencyId").GetInt32() == currencyId);

    private static decimal Figure(JsonElement row, string name) => row.GetProperty(name).GetDecimal();

    [Fact]
    public async Task A_shift_in_dollars_and_pounds_is_counted_in_each()
    {
        var admin = await FreshAdmin(Selling(_factory));
        var currencies = (await Ok(await admin.GetAsync($"{Base}/currencies"))).EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).ToList();
        Assert.Equal([Usd, Lbp], currencies); // euros are active too, but no shop keeps them in the drawer until some come in

        var id = (await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Base}/open",
            new { openingCash = 100m, others = new[] { new { currencyId = Lbp, amount = 1_000_000m } } })))).GetProperty("id").GetInt32();

        // 6.40 USD = 572,800 LBP. Pays 5 USD and 200,000 LBP, gets 75,000 LBP back (74,700 rounded to notes).
        var mixed = await Ok(await Sell(admin, 2, [Notes(Usd, 5m), Notes(Lbp, 200_000m, 75_000m)]));
        Assert.Equal(6.4m, Figure(mixed, "paid"));
        Assert.Equal(2, mixed.GetProperty("cash").GetArrayLength());
        // 3.20 USD paid with a ten: 6 dollars and the rest in pounds back, more pounds going out than came in.
        await Ok(await Sell(admin, 1, [Notes(Usd, 10m, 6m), Notes(Lbp, 0m, 72_000m)]));
        // A sale made in pounds, exact: 286,400 LBP.
        await Ok(await Sell(admin, 1, currency: Lbp));
        // A card sale leaves the drawer alone, whatever the client sends along.
        await Ok(await Sell(admin, 1, [Notes(Usd, 3.2m)], method: Card));
        // 500,000 LBP to the safe.
        await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Base}/sessions/{id}/drops", new { amount = 500_000m, currencyId = Lbp, reason = "Safe Deposit" })));

        var running = (await Ok(await admin.GetAsync($"{Base}/current"))).GetProperty("session");
        Assert.Equal(109m, Figure(In(running, Usd), "expected"));                       // 100 + 5 + 10 - 6
        Assert.Equal(9m, Figure(In(running, Usd), "sales"));
        Assert.Equal(339_400m, Figure(In(running, Lbp), "sales"));                      // 125,000 - 72,000 + 286,400
        Assert.Equal(500_000m, Figure(In(running, Lbp), "drops"));
        Assert.Equal(839_400m, Figure(In(running, Lbp), "expected"));
        Assert.Equal(16m, Figure(running, "totalSales"));                               // 6.40 + 3.20 + 3.20 (in pounds) + 3.20, all in dollars
        Assert.Equal(118.38m, Figure(running, "expectedCash"));                         // 109 + 839,400 / 89,500
        Assert.Equal(500_000m, Figure(running.GetProperty("cashDrops")[0], "amount"));

        var closed = await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Base}/sessions/{id}/close",
            new { actualCash = 110m, others = new[] { new { currencyId = Lbp, amount = 800_000m } } })));
        Assert.Equal(1m, Figure(In(closed, Usd), "difference"));
        Assert.Equal(-39_400m, Figure(In(closed, Lbp), "difference"));

        var report = await Ok(await admin.GetAsync($"{Base}/sessions/{id}/z-report"));
        Assert.Equal(16m, Figure(report, "totalSales"));
        Assert.Equal(839_400m, Figure(In(report, Lbp), "expected"));
        Assert.Equal(800_000m, Figure(In(report, Lbp), "actual"));
        Assert.Equal(1_000_000m, Figure(In(report, Lbp), "opening"));
        Assert.Contains(report.GetProperty("orders").EnumerateArray(), o => Figure(o, "totalAmount") == 286_400m);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Base}/sessions/{id}/z-report.pdf")).StatusCode);
    }

    [Fact]
    public async Task Cash_that_does_not_pay_for_the_sale_is_refused_and_nothing_is_sold()
    {
        var admin = await FreshAdmin(Selling(_factory));
        var before = await StockOf(admin, Batteries);

        await AssertProblem(await Sell(admin, 1, [Notes(Usd, 1m)]), HttpStatusCode.BadRequest, "invalid_amount");               // 2.20 short
        await AssertProblem(await Sell(admin, 1, [Notes(Usd, 20m, 5m)]), HttpStatusCode.BadRequest, "invalid_amount");         // 11.80 of change forgotten
        await AssertProblem(await Sell(admin, 1, [Notes(Usd, 1m), Notes(Usd, 2.2m)]), HttpStatusCode.BadRequest, "currency_not_found"); // one row each
        await AssertProblem(await Sell(admin, 1, [Notes(Eur, 3m)]), HttpStatusCode.BadRequest, "currency_not_found");          // not kept in the drawer
        await AssertProblem(await Sell(admin, 1, [Notes(Usd, -3m)]), HttpStatusCode.BadRequest, "validation_failed");

        Assert.Equal(before, await StockOf(admin, Batteries));
    }

    [Fact]
    public async Task The_same_key_with_other_notes_is_another_sale()
    {
        var admin = await FreshAdmin(Selling(_factory));
        var key = Guid.NewGuid().ToString("N");
        await Ok(await Sell(admin, 1, [Notes(Usd, 5m, 1.8m)], key: key));

        await AssertProblem(await Sell(admin, 1, [Notes(Usd, 10m, 6.8m)], key: key), HttpStatusCode.Conflict, "idempotency_key_reused");
    }

    [Fact]
    public async Task The_part_paid_now_of_a_sale_on_account_can_be_in_pounds()
    {
        var admin = await FreshAdmin(Selling(_factory));
        var id = (await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Base}/open", new { openingCash = 0m })))).GetProperty("id").GetInt32();
        var customer = (await Ok(await admin.GetAsync("/api/v1/pos/customers"))).GetProperty("items")[0].GetProperty("id").GetInt32();

        await Ok(await Sell(admin, 2, [Notes(Lbp, 90_000m)], customerId: customer, paidNow: 1m));

        var session = await Ok(await admin.GetAsync($"{Base}/sessions/{id}"));
        Assert.Equal(90_000m, Figure(In(session, Lbp), "expected"));
        Assert.Equal(0m, Figure(In(session, Usd), "expected"));
    }

    [Fact]
    public async Task An_expense_paid_in_pounds_comes_off_the_pounds()
    {
        var admin = await FreshAdmin(Selling(_factory));
        var id = (await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Base}/open",
            new { openingCash = 20m, others = new[] { new { currencyId = Lbp, amount = 2_000_000m } } })))).GetProperty("id").GetInt32();

        await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses", new { category = "Transport & fuel", amount = 895_000m, currencyId = Lbp, paidFrom = "drawer" })));

        var session = await Ok(await admin.GetAsync($"{Base}/sessions/{id}"));
        Assert.Equal(1_105_000m, Figure(In(session, Lbp), "expected"));
        Assert.Equal(20m, Figure(In(session, Usd), "expected"));
        Assert.Equal(10m, Figure(session, "totalCashDrops")); // worth 10 dollars in the single figure
    }

    // ---- the drawer opens on cash sales, and only then ------------------------------------------------------------

    private sealed class RecordingPrinter : IPrinterTransport
    {
        public List<byte[]> Jobs { get; } = [];
        public bool IsAvailable(string printerName) => true;
        public bool SendBytes(string printerName, byte[] data, string jobName, bool quickFail = false) { Jobs.Add(data); return true; }
        public bool SendString(string printerName, string content, string jobName) => true;
        public List<string> GetAvailablePrinters() => [];
    }

    private static bool OpensDrawer(byte[] job) => job.AsSpan().StartsWith(new byte[] { 0x1B, 0x40, 0x1B, 0x70, 0x00 });

    [Fact]
    public async Task The_drawer_opens_on_cash_sales_and_only_then()
    {
        var printer = new RecordingPrinter();
        using var host = Selling(_factory).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IPrinterTransport>();
            s.AddSingleton<IPrinterTransport>(printer);
        }));
        var admin = await FreshAdmin(host);
        async Task<List<byte[]>> JobsOf(Func<Task> act) { printer.Jobs.Clear(); await act(); return [.. printer.Jobs]; }
        Task Setting(bool on) => Ok(admin.SendAsync(Json(HttpMethod.Put, "/api/v1/settings/printing", new { openDrawerOnCashSales = on, stickerWidthMm = 40, stickerHeightMm = 25 })).Result);

        JsonElement sale = default;
        var printed = Assert.Single(await JobsOf(async () => sale = await Ok(await Sell(admin, 1, print: true))));
        Assert.True(OpensDrawer(printed) && printed.Length > 100); // one job: the signal, then the receipt

        var silent = Assert.Single(await JobsOf(async () => await Ok(await Sell(admin, 1))));
        Assert.True(OpensDrawer(silent) && silent.Length == 12); // the signal alone

        var card = Assert.Single(await JobsOf(async () => await Ok(await Sell(admin, 1, method: Card, print: true))));
        Assert.False(OpensDrawer(card));
        Assert.Empty(await JobsOf(async () => await Ok(await Sell(admin, 1, method: Card))));

        var reprint = Assert.Single(await JobsOf(async () => await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/pos/sales/{sale.GetProperty("orderId").GetInt32()}/print")))));
        Assert.False(OpensDrawer(reprint));

        await Setting(false);
        try
        {
            Assert.False((await Ok(await admin.GetAsync("/api/v1/settings/printing"))).GetProperty("openDrawerOnCashSales").GetBoolean());
            Assert.Empty(await JobsOf(async () => await Ok(await Sell(admin, 1))));
            // Settings > Printers still lets the shop try the drawer before turning it on.
            var test = Assert.Single(await JobsOf(async () => await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/settings/printers/test-drawer", new { printerName = "XP" })))));
            Assert.True(OpensDrawer(test));
        }
        finally
        {
            await Setting(true);
        }
    }
}
