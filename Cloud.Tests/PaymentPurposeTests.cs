using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cloud.Tests;

/// <summary>
/// What a payment was for: one or several of the purposes (a licence, a year of Online and the installation in one payment), with the
/// online menu as its own purpose so the menu-only clients' income shows apart.
/// </summary>
public class PaymentPurposeTests
{
    [Fact]
    public void Several_purposes_read_the_same_whatever_order_they_were_ticked_in()
    {
        Assert.Equal("Online subscription + POS licence + Set-up / installation",
            FinanceRules.JoinPurposes(["Set-up / installation", "pos licence", "Online subscription", "POS licence"]));
        Assert.Equal("Online menu + Printer paper", FinanceRules.JoinPurposes(["Printer paper", "Online menu", " "]));
        Assert.Null(FinanceRules.JoinPurposes(["", null]));
        Assert.Equal(["POS licence", "Online subscription"], FinanceRules.PurposesOf("POS licence + Online subscription"));
        Assert.Equal(["Support"], FinanceRules.PurposesOf("Support"));
        Assert.Empty(FinanceRules.PurposesOf(null));
    }

    [Fact]
    public async Task One_payment_covers_a_licence_Online_and_the_installation()
    {
        using var cloud = new CloudFactory();
        var seeded = await cloud.SeedSiteAsync(clientName: "Full Package Shop");
        var app = await ConsoleApi.SignedInAsync(cloud);

        // Ticked in any order, the purposes are kept one way.
        var paid = await ConsoleApi.JsonAsync(await app.PostAsJsonAsync($"{ConsoleApi.Api}/finance/payments", new
        {
            clientId = seeded.ClientId, amount = 650, date = "2026-11-03", method = "Cash",
            purposes = new[] { "Set-up / installation", "POS licence", "Online subscription" },
        }), HttpStatusCode.Created);
        Assert.Equal("Online subscription + POS licence + Set-up / installation", paid.GetProperty("purpose").GetString());
        var payment = await cloud.WithControlDbAsync(db => db.Payments.AsNoTracking().SingleAsync());
        Assert.Equal("Online subscription + POS licence + Set-up / installation", payment.Purpose);
        Assert.Equal(650, payment.Amount);

        // The combined payment is one line in the Finance breakdown, and the list gives its purposes one by one.
        var summary = await app.GetJsonAsync($"{ConsoleApi.Api}/finance/summary?m=2026-11");
        Assert.Contains(summary.GetProperty("byPurpose").EnumerateArray(), p => p.GetProperty("name").GetString() == "Online subscription + POS licence + Set-up / installation");
        var listed = (await app.GetJsonAsync($"{ConsoleApi.Api}/finance/payments?from=2026-11-01&to=2026-11-30"))[0];
        Assert.Equal(["Online subscription", "POS licence", "Set-up / installation"],
            listed.GetProperty("purposes").EnumerateArray().Select(x => x.GetString()).ToArray());

        var made = await app.PostAsJsonAsync($"{ConsoleApi.Api}/finance/payments",
            new { clientId = seeded.ClientId, amount = 40, date = "2026-11-04", purposes = new[] { "Hardware", "Support" } });
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        Assert.Equal("Hardware + Support", (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("purpose").GetString());
    }

    [Fact]
    public async Task A_menu_only_client_pays_for_the_online_menu_and_its_renewal_shows_what_it_paid()
    {
        using var cloud = new CloudFactory();
        var app = await ConsoleApi.SignedInAsync(cloud);
        var created = await ConsoleApi.JsonAsync(await app.PostAsJsonAsync($"{ConsoleApi.Api}/clients",
            new { name = "Menu Payer", type = "menu", until = "2026-12-04" }), HttpStatusCode.Created);
        var id = created.GetProperty("client").GetProperty("id").GetInt32();

        await ConsoleApi.JsonAsync(await app.PostAsJsonAsync($"{ConsoleApi.Api}/finance/payments",
            new { clientId = id, amount = 90, date = "2026-11-05", purposes = new[] { "Online menu" } }), HttpStatusCode.Created);
        Assert.Equal("Online menu", await cloud.WithControlDbAsync(db => db.Payments.Select(p => p.Purpose).SingleAsync()));

        // The renewal is due within 30 days: Finance names it, with last time's 90 for the menu as the guide. A payment that also
        // covered something else would not be a guide, so the menu payment is matched on its own.
        var renewal = (await app.GetJsonAsync($"{ConsoleApi.Api}/finance/summary")).GetProperty("renewals").EnumerateArray()
            .Single(r => r.GetProperty("clientId").GetInt32() == id);
        Assert.Equal("Online menu ends", renewal.GetProperty("what").GetString());
        Assert.Equal(90, renewal.GetProperty("lastPaid").GetDecimal());
    }
}
