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
/// A sale in Lebanese pounds put on the customer's account: the receipt stays in pounds, the account is kept in the shop's main currency
/// (dollars here). Whatever undoes the sale gives back exactly what it added, even when the exchange rate changed in between.
/// Each test makes its own customer, so the balance starts at zero.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SaleOnAccountCurrencyTests
{
    private const int Usd = 1, Lbp = 3, Cash = 1;
    private const int Product = 42;
    private const decimal Rate = 89500m;

    private readonly ApiFactory _factory;

    public SaleOnAccountCurrencyTests(ApiFactory factory) => _factory = factory;

    private async Task<HttpClient> AdminAsync() => (await SignedIn(Selling(_factory), ApiFactory.AdminUser, ApiFactory.AdminPin)).Browser;

    private static async Task<JsonElement> Ok(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<int> NewCustomerAsync(HttpClient admin)
        => (await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/customers",
            new { firstName = "Pound", lastName = Guid.NewGuid().ToString("N")[..10], isActive = true })), HttpStatusCode.Created)).GetProperty("id").GetInt32();

    private static async Task<decimal> BalanceAsync(HttpClient admin, int customerId)
        => (await Ok(await admin.GetAsync($"/api/v1/customers/{customerId}"))).GetProperty("customer").GetProperty("balance").GetDecimal();

    /// <summary>Sells on account in pounds (or <paramref name="currencyId"/>); <paramref name="paidShare"/> of the total is paid in cash now.</summary>
    private static async Task<(JsonElement Sale, decimal Total, decimal PaidNow)> SellOnAccountAsync(
        HttpClient admin, int customerId, int quantity = 3, decimal paidShare = 0, int currencyId = Lbp)
    {
        var cart = Cart(currencyId, [Line(Product, quantity)]);
        var total = (await Price(admin, cart)).GetProperty("total").GetDecimal();
        var paidNow = Math.Round(total * paidShare, 0);
        var sale = await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout",
            Checkout(cart, total, Cash, customerId, addToDebt: true, allowInsufficientStock: true, paidNow: paidNow > 0 ? paidNow : null))));
        Assert.True(currencyId != Lbp || total > 10_000m, "the sale is in pounds");
        return (sale, total, paidNow);
    }

    private static decimal InUsd(decimal pounds) => Math.Round(pounds / Rate, 2, MidpointRounding.AwayFromZero);

    private static int ReceiptOf(JsonElement sale) => sale.GetProperty("receiptId").GetInt32();

    /// <summary>The pound moves; always put back, the database is shared.</summary>
    private async Task WithRateAsync(float rate, Func<Task> work)
    {
        await SetRateAsync(rate);
        try { await work(); }
        finally { await SetRateAsync((float)Rate); }
    }

    private async Task SetRateAsync(float rate)
    {
        using var scope = Selling(_factory).Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        (await db.Currencies.FirstAsync(c => c.Id == Lbp)).RateToUSD = rate;
        await db.SaveChangesAsync();
    }

    private static async Task<List<JsonElement>> PaymentsAsync(HttpClient admin, int receiptId)
        => (await Ok(await admin.GetAsync($"/api/v1/receipts/{receiptId}"))).GetProperty("payments").EnumerateArray().ToList();

    private static async Task<JsonElement> ReturnAsync(HttpClient admin, int receiptId, decimal quantity, string refund = "account")
    {
        var line = (await Ok(await admin.GetAsync($"/api/v1/credit-notes/receipt/{receiptId}"))).GetProperty("lines")[0].GetProperty("receiptItemId").GetInt32();
        return await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/credit-notes",
            new { receiptId, lines = new[] { new { receiptItemId = line, quantity, restock = true } }, refundMethod = refund, reason = "Changed mind" })), HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_pound_sale_on_account_adds_its_worth_in_dollars_and_keeps_the_receipt_in_pounds()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);

        var (sale, total, _) = await SellOnAccountAsync(admin, customer);

        Assert.Equal(InUsd(total), await BalanceAsync(admin, customer));
        // The till talks about the sale in the sale's own currency.
        Assert.Equal(total, sale.GetProperty("debtAmount").GetDecimal());
        Assert.Equal(Lbp, sale.GetProperty("currencyId").GetInt32());
        var payment = Assert.Single(await PaymentsAsync(admin, ReceiptOf(sale)));
        Assert.Equal(("Customer Debt", total), (payment.GetProperty("paymentMethod").GetString(), payment.GetProperty("amount").GetDecimal()));

        var statement = await Ok(await admin.GetAsync($"/api/v1/customers/{customer}/statement"));
        var entry = Assert.Single(statement.GetProperty("entries").EnumerateArray());
        Assert.Equal(InUsd(total), entry.GetProperty("amount").GetDecimal());
        Assert.Equal(InUsd(total), statement.GetProperty("closingBalance").GetDecimal());
        Assert.Equal(0m, statement.GetProperty("openingBalance").GetDecimal());
    }

    [Fact]
    public async Task A_part_paid_pound_sale_puts_only_the_rest_on_the_account_in_dollars()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);

        var (sale, total, paidNow) = await SellOnAccountAsync(admin, customer, paidShare: 0.4m);

        Assert.Equal(InUsd(total - paidNow), await BalanceAsync(admin, customer));
        var payments = (await PaymentsAsync(admin, ReceiptOf(sale))).Select(p => (p.GetProperty("paymentMethod").GetString(), p.GetProperty("amount").GetDecimal())).ToList();
        Assert.Equal([("Cash", paidNow), ("Customer Debt", total - paidNow)], payments);

        await WithRateAsync(120_000f, async () =>
            await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{ReceiptOf(sale)}/void", new { reason = "test" }))));
        Assert.Equal(0m, await BalanceAsync(admin, customer));
    }

    [Fact]
    public async Task Moving_then_voiding_a_pound_sale_moves_and_gives_back_exactly_what_was_added_whatever_the_rate_is_now()
    {
        var admin = await AdminAsync();
        var first = await NewCustomerAsync(admin);
        var second = await NewCustomerAsync(admin);
        var (sale, total, _) = await SellOnAccountAsync(admin, first);
        var owed = InUsd(total);

        await WithRateAsync(120_000f, async () =>
        {
            var moved = await Ok(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/receipts/{ReceiptOf(sale)}/customer", new { customerId = second })));
            Assert.Equal(owed, moved.GetProperty("debtMoved").GetDecimal());
            Assert.Equal(0m, await BalanceAsync(admin, first));
            Assert.Equal(owed, await BalanceAsync(admin, second));

            var voided = await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{ReceiptOf(sale)}/void", new { reason = "test" })));
            Assert.Equal(owed, voided.GetProperty("debtReversed").GetDecimal());
        });

        Assert.Equal(0m, await BalanceAsync(admin, second));
    }

    [Fact]
    public async Task Returning_a_pound_sale_to_the_account_in_steps_gives_back_exactly_what_was_added_whatever_the_rate_is_now()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);
        var (sale, total, _) = await SellOnAccountAsync(admin, customer, quantity: 7);
        var owed = InUsd(total);

        await ReturnAsync(admin, ReceiptOf(sale), 1);
        Assert.Equal(owed - InUsd(total / 7), await BalanceAsync(admin, customer));

        await WithRateAsync(120_000f, async () =>
        {
            for (var i = 0; i < 5; i++) await ReturnAsync(admin, ReceiptOf(sale), 1);
            var last = await ReturnAsync(admin, ReceiptOf(sale), 1);
            Assert.Equal("LBP", last.GetProperty("currencyCode").GetString()); // the credit note itself stays in pounds, like its receipt
        });

        Assert.Equal(0m, await BalanceAsync(admin, customer));
        var statement = await Ok(await admin.GetAsync($"/api/v1/customers/{customer}/statement"));
        Assert.Equal(0m, statement.GetProperty("openingBalance").GetDecimal()); // the ledger explains the balance to the cent
        Assert.Equal(8, statement.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public async Task A_part_paid_pound_sale_returned_whole_to_the_account_leaves_the_part_paid_as_credit()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);
        var (sale, _, paidNow) = await SellOnAccountAsync(admin, customer, paidShare: 0.4m);

        await WithRateAsync(120_000f, async () =>
        {
            await ReturnAsync(admin, ReceiptOf(sale), 2);
            await ReturnAsync(admin, ReceiptOf(sale), 1);
        });

        // The debt came off exactly as it was added; the pounds paid at the sale are credited for what they are worth now.
        Assert.Equal(-Math.Round(paidNow / 120_000m, 2, MidpointRounding.AwayFromZero), await BalanceAsync(admin, customer), 2);
    }

    [Fact]
    public async Task A_paid_pound_sale_returned_to_the_account_credits_its_worth_in_dollars_today()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);
        var cart = Cart(Lbp, [Line(Product, 2)]);
        var total = (await Price(admin, cart)).GetProperty("total").GetDecimal();
        var sale = await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash, customer, allowInsufficientStock: true))));

        await ReturnAsync(admin, ReceiptOf(sale), 2);

        Assert.Equal(-InUsd(total), await BalanceAsync(admin, customer));
    }

    [Fact]
    public async Task A_pound_rest_worth_less_than_a_cent_still_counts_as_one_cent_and_comes_off_again()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);
        var cart = Cart(Lbp, [Line(Product)]);
        var total = (await Price(admin, cart)).GetProperty("total").GetDecimal();
        var sale = await Ok(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout",
            Checkout(cart, total, Cash, customer, addToDebt: true, allowInsufficientStock: true, paidNow: total - 200))));
        Assert.Equal(0.01m, await BalanceAsync(admin, customer));

        await Ok(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/receipts/{ReceiptOf(sale)}/void", new { reason = "test" })));
        Assert.Equal(0m, await BalanceAsync(admin, customer));
    }

    /// <summary>Entries made before the conversion existed hold the raw pounds: undoing such a sale must take the raw pounds back off.</summary>
    [Fact]
    public async Task An_old_entry_that_was_never_converted_is_given_back_as_it_was_added()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);
        var (sale, total, _) = await SellOnAccountAsync(admin, customer);
        using (var scope = Selling(_factory).Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
            (await db.CustomerDebtTransactions.SingleAsync(t => t.CustomerId == customer)).Amount = total;
            (await db.Customers.SingleAsync(c => c.Id == customer)).Balance = total;
            await db.SaveChangesAsync();
        }

        await ReturnAsync(admin, ReceiptOf(sale), 1);
        await ReturnAsync(admin, ReceiptOf(sale), 2);

        Assert.Equal(0m, await BalanceAsync(admin, customer));
    }

    [Fact]
    public async Task A_dollar_sale_on_account_is_added_and_returned_as_before()
    {
        var admin = await AdminAsync();
        var customer = await NewCustomerAsync(admin);

        var (sale, total, _) = await SellOnAccountAsync(admin, customer, currencyId: Usd);
        Assert.Equal(total, await BalanceAsync(admin, customer));

        await ReturnAsync(admin, ReceiptOf(sale), 1);
        await ReturnAsync(admin, ReceiptOf(sale), 2);
        Assert.Equal(0m, await BalanceAsync(admin, customer));
    }
}
