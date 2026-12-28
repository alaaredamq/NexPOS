using System.Net;
using System.Net.Http.Json;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cloud.Tests;

/// <summary>An expense can be spent for one client (a printer for them, the trip to install), like a payment comes from one.</summary>
public class ClientExpenseTests
{
    [Fact]
    public async Task An_expense_for_a_client_shows_on_their_page_and_stays_in_Finance_when_they_are_removed()
    {
        using var cloud = new CloudFactory();
        var seeded = await cloud.SeedSiteAsync(clientName: "Printer Shop");
        var app = await ConsoleApi.SignedInAsync(cloud);

        var made = await ConsoleApi.JsonAsync(await app.PostAsJsonAsync($"{ConsoleApi.Api}/finance/expenses", new
        {
            clientId = seeded.ClientId, amount = 120, date = "2026-11-03", category = "Hardware", payee = "PC shop", note = "Receipt printer",
        }), HttpStatusCode.Created);
        Assert.Equal(seeded.ClientId, made.GetProperty("clientId").GetInt32());

        // A general business cost has no client and does not show on the client's page.
        await ConsoleApi.JsonAsync(await app.PostAsJsonAsync($"{ConsoleApi.Api}/finance/expenses",
            new { amount = 15, date = "2026-11-04", category = "Hosting & servers" }), HttpStatusCode.Created);

        var theirs = await app.GetJsonAsync($"{ConsoleApi.Api}/clients/{seeded.ClientId}/expenses");
        Assert.Equal(1, theirs.GetArrayLength());
        Assert.Equal(120, theirs[0].GetProperty("amount").GetDecimal());
        Assert.Equal(1, (await app.GetJsonAsync($"{ConsoleApi.Api}/finance/expenses?clientId={seeded.ClientId}")).GetArrayLength());

        // Finance names the client in the details, and the client's history notes it.
        var line = (await app.GetJsonAsync($"{ConsoleApi.Api}/finance/summary?m=2026-11")).GetProperty("lines").EnumerateArray()
            .Single(l => l.GetProperty("type").GetString() == "expense" && l.GetProperty("amount").GetDecimal() == 120);
        Assert.Equal("for Printer Shop · PC shop", line.GetProperty("details").GetString());
        Assert.True(await cloud.WithControlDbAsync(db => db.ClientEvents.AnyAsync(e => e.ClientId == seeded.ClientId && e.Text.StartsWith("Expense recorded"))));

        // An unknown client is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await app.PostAsJsonAsync($"{ConsoleApi.Api}/finance/expenses",
            new { clientId = 999999, amount = 5, date = "2026-11-04", category = "Other" })).StatusCode);

        // Removing the client keeps the money spent, just no longer linked.
        Assert.Equal(HttpStatusCode.NoContent, (await app.DeleteAsync($"{ConsoleApi.Api}/clients/{seeded.ClientId}")).StatusCode);
        var left = await cloud.WithControlDbAsync(db => db.Expenses.AsNoTracking().OrderBy(e => e.Id).ToListAsync());
        Assert.Equal(2, left.Count);
        Assert.All(left, e => Assert.Null(e.ClientId));
    }
}
