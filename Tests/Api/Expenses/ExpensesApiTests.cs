using System.Net;
using System.Text.Json;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Expenses;

/// <summary>
/// Expenses: running costs that move money where they were paid from - a cash drop from the open drawer, a withdrawal from the Whish
/// wallet - in the same transaction, carry VAT for a registered shop (counted in the VAT return), and are cancelled, never deleted.
/// Other tests share the database, so totals are compared before and after.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ExpensesApiTests
{
    private const int Usd = 1;

    private readonly ApiFactory _factory;

    public ExpensesApiTests(ApiFactory factory) => _factory = factory;

    private async Task<HttpClient> Admin() => (await SignedIn(_factory, ApiFactory.AdminUser, ApiFactory.AdminPin)).Browser;

    private static Task<HttpResponseMessage> Record(HttpClient admin, string category, decimal amount, string paidFrom = "other", decimal vat = 0, string? payee = null, string? payeeVat = null)
        => admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses", new
        {
            category, amount, currencyId = Usd, paidFrom, vatAmount = vat, payee, payeeVatNumber = payeeVat, reference = "BILL-1",
        }));

    private static async Task<JsonElement> Created(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement?> OpenDrawer(HttpClient client)
    {
        var current = (await Body(await client.GetAsync("/api/v1/cash-drawer/current"))).GetProperty("session");
        return current.ValueKind == JsonValueKind.Null ? null : current;
    }

    private static async Task CloseDrawer(HttpClient admin)
    {
        if (await OpenDrawer(admin) is { } open)
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/cash-drawer/sessions/{open.GetProperty("id").GetInt32()}/close", new { actualCash = 0m }))).StatusCode);
    }

    private async Task SetVatRegisteredAsync(bool registered)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var settings = await db.StoreSettings.OrderBy(s => s.Id).FirstAsync();
        settings.VatRegistered = registered;
        settings.VatRatePercent = 11m;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task An_expense_is_recorded_listed_and_added_up_by_category_with_one_spelling()
    {
        var admin = await Admin();
        var before = await Body(await admin.GetAsync("/api/v1/expenses/summary"));
        var rentBefore = before.GetProperty("categories").EnumerateArray().Where(c => c.GetProperty("category").GetString() == "Rent").Sum(c => c.GetProperty("total").GetDecimal());

        var expense = await Created(await Record(admin, " rent ", 400m, payee: "Landlord"));

        Assert.Equal("Rent", expense.GetProperty("category").GetString()); // typed "rent", stored as the usual spelling
        Assert.StartsWith("EXP-", expense.GetProperty("number").GetString());
        Assert.Equal("other", expense.GetProperty("paidFrom").GetString());
        Assert.Equal("recorded", expense.GetProperty("status").GetString());
        Assert.Equal(0m, expense.GetProperty("vatAmount").GetDecimal()); // the shop is not VAT-registered

        var after = await Body(await admin.GetAsync("/api/v1/expenses/summary"));
        var rentAfter = after.GetProperty("categories").EnumerateArray().Where(c => c.GetProperty("category").GetString() == "Rent").Sum(c => c.GetProperty("total").GetDecimal());
        Assert.Equal(400m, rentAfter - rentBefore);

        var list = await Body(await admin.GetAsync($"/api/v1/expenses?q={expense.GetProperty("number").GetString()}"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Contains("Rent", (await Body(await admin.GetAsync("/api/v1/expenses/options"))).GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task Paid_from_the_drawer_it_needs_an_open_drawer_and_takes_the_cash_out_as_a_cash_drop()
    {
        var admin = await Admin();
        await CloseDrawer(admin);

        var refused = await Record(admin, "Transport & fuel", 12m, paidFrom: "drawer");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("drawer_not_open", (await Body(refused)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.Created, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/cash-drawer/open", new { openingCash = 100m }))).StatusCode);
        try
        {
            var expected = (await OpenDrawer(admin))!.Value.GetProperty("expectedCash").GetDecimal();

            var expense = await Created(await Record(admin, "Transport & fuel", 12m, paidFrom: "drawer"));

            var drawer = (await OpenDrawer(admin))!.Value;
            Assert.Equal(expected - 12m, drawer.GetProperty("expectedCash").GetDecimal());
            Assert.Contains(drawer.GetProperty("cashDrops").EnumerateArray(), d => d.GetProperty("reason").GetString() == $"Expense {expense.GetProperty("number").GetString()}");
        }
        finally
        {
            await CloseDrawer(admin);
        }
    }

    [Fact]
    public async Task Paid_by_Whish_it_is_a_withdrawal_in_the_Whish_wallet()
    {
        var admin = await Admin();
        var wallets = await Body(await admin.GetAsync("/api/v1/wallets"));
        var whish = wallets.EnumerateArray().FirstOrDefault(w => w.GetProperty("provider").GetString() == "Whish");
        if (whish.ValueKind != JsonValueKind.Object)
        {
            var created = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/wallets/whish", new { accountNumber = "70 123 456" }));
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
            whish = await Body(created);
        }
        var walletId = whish.GetProperty("id").GetInt32();
        decimal Usd(JsonElement wallet) => wallet.GetProperty("balances").EnumerateArray().Where(b => b.GetProperty("currencyId").GetInt32() == ExpensesApiTests.Usd).Sum(b => b.GetProperty("balance").GetDecimal());
        var before = Usd(await Body(await admin.GetAsync($"/api/v1/wallets/{walletId}")));

        await Created(await Record(admin, "Internet & phone", 35m, paidFrom: "whish"));

        Assert.Equal(before - 35m, Usd(await Body(await admin.GetAsync($"/api/v1/wallets/{walletId}"))));
    }

    [Fact]
    public async Task A_registered_shops_expense_vat_counts_as_vat_paid_in_the_vat_return()
    {
        var admin = await Admin();
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        var before = await Body(await admin.GetAsync($"/api/v1/reports/vat?from={today}&to={today}"));

        await SetVatRegisteredAsync(true);
        JsonElement expense;
        try
        {
            // 111.00 with 11.00 VAT inside, from a payee without a VAT number.
            expense = await Created(await Record(admin, "Maintenance & repairs", 111m, vat: 11m, payee: "Fix-it"));
            var tooMuch = await Record(admin, "Maintenance & repairs", 10m, vat: 10m);
            Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
            Assert.Equal("bad_vat", (await Body(tooMuch)).GetProperty("code").GetString());
        }
        finally
        {
            await SetVatRegisteredAsync(false);
        }

        Assert.Equal(11m, expense.GetProperty("vatAmount").GetDecimal());
        var after = await Body(await admin.GetAsync($"/api/v1/reports/vat?from={today}&to={today}"));
        Assert.Equal(11m * 89500m, after.GetProperty("inputVatLbp").GetDecimal() - before.GetProperty("inputVatLbp").GetDecimal());
        Assert.Equal(1, after.GetProperty("purchasesWithoutSupplierVatNumber").GetInt32() - before.GetProperty("purchasesWithoutSupplierVatNumber").GetInt32());
        decimal ExpenseVat(JsonElement report) => report.GetProperty("expenses").EnumerateArray().Sum(r => r.GetProperty("vat").GetDecimal());
        Assert.Equal(11m, ExpenseVat(after) - ExpenseVat(before));
    }

    [Fact]
    public async Task A_cancelled_expense_leaves_the_totals_and_cannot_be_cancelled_twice()
    {
        var admin = await Admin();
        var expense = await Created(await Record(admin, "Cleaning & supplies", 9m));
        var id = expense.GetProperty("id").GetInt32();
        var before = (await Body(await admin.GetAsync("/api/v1/expenses/summary"))).GetProperty("cancelledCount").GetInt32();

        var cancelled = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/expenses/{id}/cancel", new { reason = "typed twice" }));
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var body = await Body(cancelled);
        Assert.Equal("cancelled", body.GetProperty("status").GetString());
        Assert.Equal("typed twice", body.GetProperty("cancelReason").GetString());
        Assert.Equal(before + 1, (await Body(await admin.GetAsync("/api/v1/expenses/summary"))).GetProperty("cancelledCount").GetInt32());

        var again = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/expenses/{id}/cancel", new { reason = "again" }));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Rules_that_are_broken_save_nothing_and_a_cashier_has_no_access()
    {
        var admin = await Admin();
        var count = (await Body(await admin.GetAsync("/api/v1/expenses"))).GetProperty("total").GetInt32();

        Assert.Equal(HttpStatusCode.BadRequest, (await Record(admin, "Rent", 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/expenses", new
        {
            category = "Rent", amount = 5m, currencyId = Usd, paidFrom = "other", expenseDate = DateTime.Now.AddDays(3).ToString("yyyy-MM-dd"),
        }))).StatusCode);
        Assert.Equal(count, (await Body(await admin.GetAsync("/api/v1/expenses"))).GetProperty("total").GetInt32());

        var (cashier, _) = await Cashier(_factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/v1/expenses")).StatusCode);
    }
}
