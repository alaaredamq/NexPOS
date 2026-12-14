using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Vouchers;

/// <summary>
/// Money owed, collected and paid: a sale on account in pounds goes on a dollar balance at the day's rate; a customer paying is a
/// numbered receipt voucher whose cash lands in the drawer; paying a supplier is a payment voucher whose cash leaves it; a cancelled
/// voucher puts the balance and the money back; hand corrections need a reason and their own permission.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class VouchersApiTests
{
    private const int Usd = 1, Lbp = 3, Cash = 1;
    private const string Drawer = "/api/v1/cash-drawer";

    /// <summary>Product 48 costs 3.20 USD, 286,400 LBP at the demo shop's 89,500.</summary>
    private const int Batteries = 48;

    private readonly ApiFactory _factory;

    public VouchersApiTests(ApiFactory factory) => _factory = factory;

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..14];

    private static async Task<JsonElement> Ok(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await Body(response);
    }

    private async Task<HttpClient> AdminWithOpenDrawer()
    {
        var admin = (await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin)).Browser;
        var current = await Body(await admin.GetAsync($"{Drawer}/current"));
        if (!current.GetProperty("status").GetProperty("isOpen").GetBoolean())
            await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Drawer}/open", new { openingCash = 0m })));
        return admin;
    }

    private async Task<HttpClient> AdminWithClosedDrawer()
    {
        var admin = (await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin)).Browser;
        var current = await Body(await admin.GetAsync($"{Drawer}/current"));
        if (current.GetProperty("status").GetProperty("isOpen").GetBoolean())
            await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"{Drawer}/sessions/{current.GetProperty("session").GetProperty("id").GetInt32()}/close", new { actualCash = 0 })));
        return admin;
    }

    /// <summary>What the open drawer expects in one currency.</summary>
    private static async Task<decimal> Expected(HttpClient admin, int currencyId)
    {
        var current = await Ok(await admin.GetAsync($"{Drawer}/current"));
        var session = current.GetProperty("session");
        return session.GetProperty("cash").EnumerateArray()
            .Where(c => c.GetProperty("currencyId").GetInt32() == currencyId)
            .Select(c => c.GetProperty("expected").GetDecimal()).FirstOrDefault();
    }

    private static async Task<int> Customer(HttpClient admin, decimal owes = 0)
    {
        var id = (await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/customers", new { firstName = "Rana", lastName = Unique("Vou") })))).GetProperty("id").GetInt32();
        if (owes > 0)
            await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{id}/debt-transactions", new { amount = owes, customerOwesMore = true, note = "Old notebook debt" })));
        return id;
    }

    private static async Task<decimal> CustomerBalance(HttpClient admin, int id)
        => (await Ok(await admin.GetAsync($"/api/v1/customers/{id}"))).GetProperty("customer").GetProperty("balance").GetDecimal();

    private static async Task<int> Supplier(HttpClient admin, decimal owed = 0)
    {
        var id = (await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/suppliers", new { name = Unique("Sup"), currencyId = Usd, isActive = true }))))
            .GetProperty("id").GetInt32();
        if (owed > 0)
            await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/suppliers/{id}/debt-transactions", new { amount = owed, iOweMore = true, note = "Opening balance" })));
        return id;
    }

    private static async Task<decimal> SupplierBalance(HttpClient admin, int id)
        => (await Ok(await admin.GetAsync($"/api/v1/suppliers/{id}"))).GetProperty("balance").GetDecimal();

    private static Task<HttpResponseMessage> Collect(HttpClient client, int customerId, decimal amount, int currencyId = Usd, string method = "cash", string? reference = null)
        => client.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{customerId}/payments", new { amount, currencyId, method, reference }));

    private static Task<HttpResponseMessage> Pay(HttpClient client, int supplierId, decimal amount, int currencyId = Usd, string method = "cash")
        => client.SendAsync(Json(HttpMethod.Post, $"/api/v1/suppliers/{supplierId}/payments", new { amount, currencyId, method }));

    private static int Sequence(JsonElement voucher) => int.Parse(voucher.GetProperty("number").GetString()![3..]);

    [Fact]
    public async Task A_sale_on_account_in_pounds_goes_on_the_balance_in_the_main_currency()
    {
        var admin = await AdminWithOpenDrawer();
        var customer = await Customer(admin);

        // 2 batteries = 572,800 LBP = 6.40 USD.
        var cart = Cart(Lbp, [Line(Batteries, 2)]);
        var total = (await Price(admin, cart)).GetProperty("total").GetDecimal();
        Assert.Equal(572_800m, total);
        await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout",
            Checkout(cart, total, Cash, customerId: customer, addToDebt: true, allowInsufficientStock: true))));

        Assert.Equal(6.40m, await CustomerBalance(admin, customer));
        var sale = (await Ok(await admin.GetAsync($"/api/v1/customers/{customer}/debt-transactions"))).GetProperty("items")[0];
        Assert.Equal("Sale", sale.GetProperty("type").GetString());
        Assert.Equal(6.40m, sale.GetProperty("amount").GetDecimal());
        Assert.Equal("LBP", sale.GetProperty("currencyCode").GetString());
        Assert.Equal(572_800m, sale.GetProperty("currencyAmount").GetDecimal());

        // Paying it off in pounds clears it exactly.
        var paid = await Ok(await Collect(admin, customer, 572_800m, Lbp));
        Assert.Equal(0m, paid.GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task A_return_of_a_pound_sale_to_the_account_gives_back_dollars_at_the_sales_own_rate()
    {
        var admin = await AdminWithOpenDrawer();
        var customer = await Customer(admin);
        var cart = Cart(Lbp, [Line(Batteries, 2)]);
        var total = (await Price(admin, cart)).GetProperty("total").GetDecimal();
        var sale = await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout",
            Checkout(cart, total, Cash, customerId: customer, addToDebt: true, allowInsufficientStock: true))));
        var receiptId = sale.GetProperty("receiptId").GetInt32();

        var view = await Ok(await admin.GetAsync($"/api/v1/credit-notes/receipt/{receiptId}"));
        var line = view.GetProperty("lines")[0].GetProperty("receiptItemId").GetInt32();
        await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/credit-notes",
            new { receiptId, lines = new[] { new { receiptItemId = line, quantity = 1m, restock = true } }, refundMethod = "account", reason = "One was flat" })));

        // Half of 6.40 USD, not 286,400 "dollars".
        Assert.Equal(3.20m, await CustomerBalance(admin, customer));
    }

    [Fact]
    public async Task A_cash_payment_lands_in_the_drawer_in_its_own_notes_and_gets_the_next_number()
    {
        var admin = await AdminWithOpenDrawer();
        var customer = await Customer(admin, owes: 50m);
        var usdBefore = await Expected(admin, Usd);
        var lbpBefore = await Expected(admin, Lbp);

        var first = await Ok(await Collect(admin, customer, 20m));
        var voucher = first.GetProperty("voucher");
        Assert.StartsWith("RV-", voucher.GetProperty("number").GetString());
        Assert.Equal("cash", voucher.GetProperty("method").GetString());
        Assert.Equal(30m, first.GetProperty("balance").GetDecimal());

        // 895,000 LBP counts as 10 USD on the account and goes into the drawer's pounds.
        var second = await Ok(await Collect(admin, customer, 895_000m, Lbp));
        Assert.Equal(Sequence(voucher) + 1, Sequence(second.GetProperty("voucher")));
        Assert.Equal(10m, second.GetProperty("voucher").GetProperty("accountAmount").GetDecimal());
        Assert.Equal(20m, await CustomerBalance(admin, customer));

        Assert.Equal(usdBefore + 20m, await Expected(admin, Usd));
        Assert.Equal(lbpBefore + 895_000m, await Expected(admin, Lbp));

        // The ledger shows payments as payments, with their voucher.
        var row = (await Ok(await admin.GetAsync($"/api/v1/customers/{customer}/debt-transactions"))).GetProperty("items")[0];
        Assert.Equal("Payment", row.GetProperty("type").GetString());
        Assert.Equal(second.GetProperty("voucher").GetProperty("id").GetInt32(), row.GetProperty("voucherId").GetInt32());

        // The paper: an A4 PDF, and it is listed on the customer.
        var pdf = await admin.GetAsync($"/api/v1/customers/{customer}/payments/{voucher.GetProperty("id").GetInt32()}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal(2, (await Ok(await admin.GetAsync($"/api/v1/customers/{customer}/payments"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Cancelling_a_payment_puts_the_debt_and_the_cash_back_and_keeps_the_voucher()
    {
        var admin = await AdminWithOpenDrawer();
        var customer = await Customer(admin, owes: 40m);
        var before = await Expected(admin, Usd);
        var id = (await Ok(await Collect(admin, customer, 15m))).GetProperty("voucher").GetProperty("id").GetInt32();
        Assert.Equal(before + 15m, await Expected(admin, Usd));

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{customer}/payments/{id}/cancel", new { reason = "" })),
            HttpStatusCode.BadRequest, "validation_failed");
        var cancelled = await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{customer}/payments/{id}/cancel", new { reason = "Typed twice" })));
        Assert.True(cancelled.GetProperty("voucher").GetProperty("isCancelled").GetBoolean());
        Assert.Equal(40m, cancelled.GetProperty("balance").GetDecimal());
        Assert.Equal(before, await Expected(admin, Usd));

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{customer}/payments/{id}/cancel", new { reason = "Again" })),
            HttpStatusCode.Conflict, "already_cancelled");
        Assert.Equal(1, (await Ok(await admin.GetAsync($"/api/v1/customers/{customer}/payments"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Cash_needs_an_open_drawer_and_nothing_is_saved_without_one()
    {
        var admin = await AdminWithClosedDrawer();
        var customer = await Customer(admin, owes: 25m);

        await AssertProblem(await Collect(admin, customer, 10m), HttpStatusCode.Conflict, "drawer_not_open");
        Assert.Equal(25m, await CustomerBalance(admin, customer));

        // A cheque needs no drawer.
        var cheque = await Ok(await Collect(admin, customer, 10m, method: "cheque", reference: "BLC 004512"));
        Assert.Equal("BLC 004512", cheque.GetProperty("voucher").GetProperty("reference").GetString());
        Assert.Equal(15m, await CustomerBalance(admin, customer));
    }

    [Fact]
    public async Task Paying_a_supplier_in_cash_takes_it_out_of_the_drawer_and_off_what_the_shop_owes()
    {
        var admin = await AdminWithOpenDrawer();
        var supplier = await Supplier(admin, owed: 100m);
        var before = await Expected(admin, Usd);

        var paid = await Ok(await Pay(admin, supplier, 60m));
        Assert.StartsWith("PV-", paid.GetProperty("voucher").GetProperty("number").GetString());
        Assert.Equal(40m, paid.GetProperty("balance").GetDecimal());
        Assert.Equal(before - 60m, await Expected(admin, Usd));

        var row = (await Ok(await admin.GetAsync($"/api/v1/suppliers/{supplier}/debt-transactions"))).GetProperty("items")[0];
        Assert.Equal("payment", row.GetProperty("kind").GetString());
        Assert.Equal(-60m, row.GetProperty("amount").GetDecimal());

        var id = paid.GetProperty("voucher").GetProperty("id").GetInt32();
        var cancelled = await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/suppliers/{supplier}/payments/{id}/cancel", new { reason = "Wrong supplier" })));
        Assert.Equal(100m, cancelled.GetProperty("balance").GetDecimal());
        Assert.Equal(before, await Expected(admin, Usd));

        // Another supplier's voucher is not found through this one.
        var other = await Supplier(admin);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/suppliers/{other}/payments/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_Whish_payment_to_a_supplier_from_the_wallet_page_lowers_what_the_shop_owes()
    {
        var admin = await AdminWithOpenDrawer();
        var supplier = await Supplier(admin, owed: 80m);

        var wallets = await Ok(await admin.GetAsync("/api/v1/wallets"));
        var whish = wallets.EnumerateArray().FirstOrDefault(w => w.GetProperty("provider").GetString() == "Whish");
        var walletId = whish.ValueKind == JsonValueKind.Object
            ? whish.GetProperty("id").GetInt32()
            : (await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/wallets/whish", new { accountNumber = "70 123 456" })))).GetProperty("id").GetInt32();

        var row = await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/wallets/{walletId}/transactions",
            new { type = "SupplierPayment", amount = 30m, currencyId = Usd, supplierId = supplier, reference = "WH-778" })));
        Assert.Equal(-30m, row.GetProperty("amount").GetDecimal());
        Assert.Equal(50m, await SupplierBalance(admin, supplier));

        var voucher = (await Ok(await admin.GetAsync($"/api/v1/suppliers/{supplier}/payments"))).GetProperty("items")[0];
        Assert.Equal("whish", voucher.GetProperty("method").GetString());
        Assert.Equal("WH-778", voucher.GetProperty("reference").GetString());
    }

    [Fact]
    public async Task A_supplier_with_a_balance_keeps_its_currency()
    {
        var admin = await AdminWithOpenDrawer();
        var supplier = await Supplier(admin, owed: 500m);
        var current = await Ok(await admin.GetAsync($"/api/v1/suppliers/{supplier}"));

        var edit = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/suppliers/{supplier}",
            new { name = current.GetProperty("name").GetString(), currencyId = Lbp, isActive = true }));
        await AssertProblem(edit, HttpStatusCode.Conflict, "supplier_currency_has_balance");
        Assert.Equal(Usd, (await Ok(await admin.GetAsync($"/api/v1/suppliers/{supplier}"))).GetProperty("currencyId").GetInt32());
    }

    [Fact]
    public async Task A_correction_needs_a_reason_and_a_cashier_may_collect_but_not_correct()
    {
        var admin = await AdminWithOpenDrawer();
        var customer = await Customer(admin, owes: 30m);

        var noReason = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{customer}/debt-transactions", new { amount = 5m, customerOwesMore = false }));
        await AssertProblem(noReason, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True((await Body(noReason)).GetProperty("errors").TryGetProperty("note", out _));
        Assert.Equal(30m, await CustomerBalance(admin, customer));

        var cashier = (await Cashier(Selling(_factory))).Browser;
        await AssertProblem(await cashier.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{customer}/debt-transactions",
            new { amount = 5m, customerOwesMore = false, note = "Forgive it" })), HttpStatusCode.Forbidden, "forbidden");
        // A card payment moves no cash, so the cashier needs no drawer for it.
        var paid = await Ok(await Collect(cashier, customer, 5m, method: "card"));
        Assert.Equal(25m, paid.GetProperty("balance").GetDecimal());
    }
}
