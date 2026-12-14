using System.Net;
using System.Text.Json;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Xunit;

namespace Tests.Api.Statements;

/// <summary>
/// Statements of account (<c>customers/{id}/statement</c>, <c>suppliers/{id}/statement</c>): the opening balance at the start of the period,
/// every movement in it with the running balance, the period's totals, and a closing balance that always ends on the account's balance -
/// also for accounts whose balance was set without ledger entries (the demo data). Plus the PDF, the print and the refusals.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StatementApiTests : CatalogApiTestBase
{
    public StatementApiTests(ApiFactory factory) : base(factory)
    {
    }

    private static string Day(int offset) => DateTime.Now.Date.AddDays(offset).ToString("yyyy-MM-dd");

    private static async Task<int> CustomerAsync(HttpClient admin)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/customers", new { firstName = "Statement", lastName = $"T{Guid.NewGuid():N}"[..12] }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task CustomerDebtAsync(HttpClient admin, int id, decimal amount, bool owesMore, string? note = "Opening balance")
        => Assert.Equal(HttpStatusCode.Created, (await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{id}/debt-transactions",
            new { amount, customerOwesMore = owesMore, note }))).StatusCode);

    private static async Task<JsonElement> StatementAsync(HttpClient client, string party, int id, string query = "")
    {
        var response = await client.GetAsync($"/api/v1/{party}/{id}/statement{query}");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task A_customer_statement_lists_every_movement_with_the_running_balance_and_its_totals()
    {
        var admin = await Admin();
        var id = await CustomerAsync(admin);
        await CustomerDebtAsync(admin, id, 50m, owesMore: true, "Old tab");
        await CustomerDebtAsync(admin, id, 20m, owesMore: false, "Cash");
        await CustomerDebtAsync(admin, id, 5m, owesMore: true);

        var s = await StatementAsync(admin, "customers", id);

        Assert.Equal(JsonValueKind.Null, s.GetProperty("from").ValueKind); // no from: the whole history
        Assert.Equal(Day(0), s.GetProperty("to").GetString());
        Assert.Equal(0m, s.GetProperty("openingBalance").GetDecimal());
        var entries = s.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal([50m, -20m, 5m], entries.Select(e => e.GetProperty("amount").GetDecimal()));
        Assert.Equal([50m, 30m, 35m], entries.Select(e => e.GetProperty("balance").GetDecimal()));
        Assert.All(entries, e => Assert.Equal("ManualAdjustment", e.GetProperty("kind").GetString()));
        Assert.Equal("Old tab", entries[0].GetProperty("note").GetString());
        Assert.Equal(55m, s.GetProperty("increases").GetDecimal());
        Assert.Equal(20m, s.GetProperty("decreases").GetDecimal());
        Assert.Equal(35m, s.GetProperty("closingBalance").GetDecimal());
        Assert.Equal(35m, s.GetProperty("balanceNow").GetDecimal());
        Assert.False(string.IsNullOrEmpty(s.GetProperty("currencyNotation").GetString()));
    }

    [Fact]
    public async Task The_period_moves_earlier_movements_into_the_opening_balance_and_leaves_later_ones_out()
    {
        var admin = await Admin();
        var id = await CustomerAsync(admin);
        await CustomerDebtAsync(admin, id, 40m, owesMore: true);
        await CustomerDebtAsync(admin, id, 15m, owesMore: false);

        var after = await StatementAsync(admin, "customers", id, $"?from={Day(1)}&to={Day(1)}");
        Assert.Equal(25m, after.GetProperty("openingBalance").GetDecimal());
        Assert.Equal(0, after.GetProperty("entries").GetArrayLength());
        Assert.Equal(25m, after.GetProperty("closingBalance").GetDecimal());

        var before = await StatementAsync(admin, "customers", id, $"?to={Day(-1)}");
        Assert.Equal(0, before.GetProperty("entries").GetArrayLength());
        Assert.Equal(0m, before.GetProperty("closingBalance").GetDecimal());
        Assert.Equal(25m, before.GetProperty("balanceNow").GetDecimal()); // the page says the balance today differs

        var today = await StatementAsync(admin, "customers", id, $"?from={Day(0)}&to={Day(0)}");
        Assert.Equal(0m, today.GetProperty("openingBalance").GetDecimal());
        Assert.Equal(2, today.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public async Task A_balance_the_ledger_does_not_explain_is_part_of_the_opening_so_the_statement_ends_on_the_balance()
    {
        var admin = await Admin();
        var customers = await Body(await admin.GetAsync("/api/v1/customers?pageSize=100"));
        foreach (var customer in customers.GetProperty("items").EnumerateArray().Where(c => c.GetProperty("balance").GetDecimal() != 0).Take(5))
        {
            var s = await StatementAsync(admin, "customers", customer.GetProperty("id").GetInt32());
            Assert.Equal(customer.GetProperty("balance").GetDecimal(), s.GetProperty("closingBalance").GetDecimal());
            Assert.Equal(s.GetProperty("balanceNow").GetDecimal(), s.GetProperty("closingBalance").GetDecimal());
            var last = s.GetProperty("entries").EnumerateArray().LastOrDefault();
            if (last.ValueKind != JsonValueKind.Undefined)
                Assert.Equal(last.GetProperty("balance").GetDecimal(), s.GetProperty("closingBalance").GetDecimal());
        }
    }

    [Fact]
    public async Task A_supplier_statement_follows_the_supplier_ledger_in_the_suppliers_currency()
    {
        var admin = await Admin();
        var options = await Body(await admin.GetAsync("/api/v1/suppliers/options"));
        var created = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/suppliers",
            new { name = $"Stmt-{Guid.NewGuid():N}"[..20], currencyId = options.GetProperty("defaultCurrencyId").GetInt32(), isActive = true }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Body(created)).GetProperty("id").GetInt32();
        foreach (var (amount, iOweMore) in new[] { (100m, true), (40m, false) })
            Assert.Equal(HttpStatusCode.Created, (await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/suppliers/{id}/debt-transactions",
                new { amount, iOweMore, note = "Opening balance" }))).StatusCode);

        var s = await StatementAsync(admin, "suppliers", id);

        Assert.Equal([100m, 60m], s.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("balance").GetDecimal()));
        Assert.Equal(100m, s.GetProperty("increases").GetDecimal());
        Assert.Equal(40m, s.GetProperty("decreases").GetDecimal());
        Assert.Equal(60m, s.GetProperty("closingBalance").GetDecimal());
    }

    [Fact]
    public async Task The_statement_downloads_as_a_pdf_and_goes_to_the_receipt_printer()
    {
        var admin = await Admin();
        var id = await CustomerAsync(admin);
        await CustomerDebtAsync(admin, id, 12.5m, owesMore: true);

        var pdf = await admin.GetAsync($"/api/v1/customers/{id}/statement/pdf?from={Day(-30)}&to={Day(0)}");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));

        var print = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/customers/{id}/statement/print"));
        Assert.Equal(HttpStatusCode.OK, print.StatusCode);
        var answer = await Body(print);
        Assert.True(answer.TryGetProperty("printed", out _));
        Assert.False(string.IsNullOrEmpty(answer.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task A_backwards_period_an_unknown_account_and_a_missing_permission_are_refused()
    {
        var admin = await Admin();
        var id = await CustomerAsync(admin);

        var backwards = await admin.GetAsync($"/api/v1/customers/{id}/statement?from={Day(0)}&to={Day(-1)}");
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
        await AssertProblem(await admin.GetAsync("/api/v1/customers/999999/statement"), HttpStatusCode.NotFound, "not_found");
        await AssertProblem(await admin.GetAsync("/api/v1/suppliers/999999/statement/pdf"), HttpStatusCode.NotFound, "not_found");

        var cashier = await Cashier();
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync($"/api/v1/customers/{id}/statement")).StatusCode);
        await AssertProblem(await cashier.GetAsync("/api/v1/suppliers/1/statement"), HttpStatusCode.Forbidden, "forbidden");
    }
}
