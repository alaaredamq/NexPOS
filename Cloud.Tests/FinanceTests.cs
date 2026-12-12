using System.Net;
using System.Net.Http.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cloud.Tests;

/// <summary>The rules and sums behind the Finance dashboard, without a web server.</summary>
public class FinanceRulesTests
{
    [Theory]
    [InlineData("1250", 1250)]
    [InlineData("1,250.50", 1250.50)]
    [InlineData("$ 80", 80)]
    [InlineData(" 0.01 ", 0.01)]
    public void Amounts_are_read_as_typed(string text, decimal expected)
    {
        Assert.True(FinanceRules.TryParseAmount(text, out var amount));
        Assert.Equal(expected, amount);
    }

    // "Whish" (the old name) and any spelling of a usual method are saved one way, so totals by method do not split.
    [Theory]
    [InlineData("Whish", "Whish Money")]
    [InlineData(" whish money ", "Whish Money")]
    [InlineData("cash", "Cash")]
    [InlineData("Western Union", "Western Union")]
    [InlineData(null, "Other")]
    public void Paid_by_is_saved_with_one_spelling(string? typed, string saved) => Assert.Equal(saved, FinanceRules.Method(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("1.005")]
    [InlineData("10000001")]
    [InlineData("1.2.3")]
    [InlineData("-5")]
    [InlineData("12abc")]
    public void Nonsense_zero_and_absurd_amounts_are_refused(string? text)
        => Assert.False(FinanceRules.TryParseAmount(text, out _));

    [Fact]
    public void A_budget_carries_forward_until_a_later_one_replaces_it()
    {
        var budgets = new[]
        {
            new FinanceBudget { Month = new DateOnly(2026, 3, 1), IncomeTarget = 1000 },
            new FinanceBudget { Month = new DateOnly(2026, 8, 1), IncomeTarget = 2000, SpendingLimit = 500 },
        };
        Assert.Null(FinanceRules.BudgetFor(budgets, new DateOnly(2026, 2, 28)));
        Assert.Equal(1000, FinanceRules.BudgetFor(budgets, new DateOnly(2026, 7, 31))!.IncomeTarget);
        Assert.Equal(2000, FinanceRules.BudgetFor(budgets, new DateOnly(2026, 8, 15))!.IncomeTarget);
        Assert.Equal(2000, FinanceRules.BudgetFor(budgets, new DateOnly(2027, 5, 1))!.IncomeTarget);
    }

    [Theory]
    [InlineData("2026-11", null, "November 2026", false)]
    [InlineData(null, "2025", "2025", true)]
    [InlineData("garbage", null, "November 2026", false)]
    [InlineData("1999-01", "0", "November 2026", false)]
    public void The_period_comes_from_the_address_or_defaults_to_this_month(string? m, string? y, string label, bool year)
    {
        var p = FinancePeriod.Parse(m, y, new DateOnly(2026, 11, 5));
        Assert.Equal(label, p.Label);
        Assert.Equal(year, p.IsYear);
    }

    [Fact]
    public void The_report_adds_up_the_period_and_compares_it_with_the_one_before()
    {
        var acme = new Client { Id = 1, Name = "Acme" };
        var payments = new List<Payment>
        {
            new() { ClientId = 1, Client = acme, Payer = "Acme", Amount = 100, ReceivedOn = new(2026, 11, 2), Purpose = "Online subscription" },
            new() { ClientId = 1, Client = acme, Payer = "Old Acme name", Amount = 50, ReceivedOn = new(2026, 11, 20), Purpose = "Support" },
            new() { ClientId = null, Payer = "Capital", Amount = 1000, ReceivedOn = new(2026, 11, 1), Purpose = "Other" },
            new() { ClientId = 1, Client = acme, Payer = "Acme", Amount = 80, ReceivedOn = new(2026, 10, 3), Purpose = "Online subscription" },
            new() { ClientId = 1, Client = acme, Payer = "Acme", Amount = 999, ReceivedOn = new(2026, 12, 1), Purpose = "Online subscription" },
        };
        var expenses = new List<Expense>
        {
            new() { Amount = 30, SpentOn = new(2026, 11, 3), Category = "Hosting & servers" },
            new() { Amount = 20, SpentOn = new(2026, 11, 4), Category = "hosting & servers" },
            new() { Amount = 200, SpentOn = new(2026, 11, 9), Category = "Marketing" },
            new() { Amount = 40, SpentOn = new(2026, 10, 9), Category = "Marketing" },
        };
        var budgets = new List<FinanceBudget> { new() { Month = new(2026, 1, 1), IncomeTarget = 500, SpendingLimit = 200 } };

        var r = FinanceReport.Build(FinancePeriod.Month(new(2026, 11, 5)), payments, expenses, budgets);

        Assert.Equal(1150, r.Income);
        Assert.Equal(250, r.Expenses);
        Assert.Equal(900, r.Profit);
        Assert.Equal(78, r.Margin);
        Assert.Equal(80, r.PreviousIncome);
        Assert.Equal(40, r.PreviousExpenses);
        // Up to the end of November: everything but December's payment.
        Assert.Equal(1230 - 290, r.Balance);
        Assert.Equal(1, r.PayingClients);

        // One row per client, under its current name, even though a payment was recorded under an older one.
        Assert.Equal([("Capital", 1000m, 1), ("Acme", 150m, 2)], r.ByPayer.Select(x => (x.Name, x.Amount, x.Count)));
        // Categories group regardless of case.
        Assert.Equal([("Marketing", 200m), ("Hosting & servers", 50m)], r.ByCategory.Select(x => (x.Name, x.Amount)));

        Assert.Equal(500, r.IncomeBudget!.Planned);
        Assert.Equal(-50, r.SpendingBudget!.Left);
        Assert.Equal(100, r.SpendingBudget.Percent); // the meter is capped; the label carries the real figure
        Assert.Equal(125, r.SpendingBudget.PercentRounded);

        Assert.Equal(12, r.Trend.Count);
        Assert.Equal(new DateOnly(2026, 11, 1), r.Trend[^1].Month);
        Assert.Equal(1150, r.Trend[^1].Income);
        Assert.Equal(80, r.Trend[^2].Income);
    }

    [Fact]
    public void A_year_adds_up_the_budget_in_force_each_month()
    {
        var budgets = new List<FinanceBudget>
        {
            new() { Month = new(2026, 1, 1), IncomeTarget = 100 },
            new() { Month = new(2026, 7, 1), IncomeTarget = 200, SpendingLimit = 50 },
        };
        var r = FinanceReport.Build(FinancePeriod.Year(2026), [], [], budgets);
        Assert.Equal(6 * 100 + 6 * 200, r.IncomeBudget!.Planned);
        Assert.Equal(6 * 50, r.SpendingBudget!.Planned);
    }

    [Theory]
    [InlineData(1250, "$1,250")]
    [InlineData(1250.5, "$1,250.50")]
    [InlineData(-300, "-$300")]
    public void Money_reads_plainly(decimal amount, string expected)
    {
        var fmt = new PortalFormat(Microsoft.Extensions.Options.Options.Create(new CloudOptions()), TimeProvider.System);
        Assert.Equal(expected, fmt.Money(amount));
    }
}

/// <summary>Finance as the console keeps it: recording, budgets, the dashboard, the export, and what happens when a client goes.</summary>
public class FinancePortalTests : IClassFixture<CloudFactory>
{
    private const string Api = ConsoleApi.Api;
    private readonly CloudFactory _cloud;

    public FinancePortalTests(CloudFactory cloud) => _cloud = cloud;

    [Fact]
    public async Task Finance_needs_sign_in()
    {
        var anonymous = _cloud.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Api}/finance/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Api}/finance/export")).StatusCode);
    }

    [Fact]
    public async Task Payments_and_expenses_show_on_the_dashboard_and_in_the_export()
    {
        // Its own cloud: the totals below must not pick up other tests' payments.
        using var cloud = new CloudFactory();
        var seeded = await cloud.SeedSiteAsync(clientName: "Finance Bakery");
        var c = await ConsoleApi.SignedInAsync(cloud);

        await ConsoleApi.JsonAsync(await c.PostAsJsonAsync($"{Api}/finance/payments", new
        {
            clientId = seeded.ClientId, amount = 1200, date = "2026-11-03", method = "Whish", purpose = "Online subscription", reference = "=HYPERLINK(\"x\")",
        }), HttpStatusCode.Created);
        await ConsoleApi.JsonAsync(await c.PostAsJsonAsync($"{Api}/finance/payments", new { payer = "Owner capital", amount = 500, date = "2026-11-01" }), HttpStatusCode.Created);
        await ConsoleApi.JsonAsync(await c.PostAsJsonAsync($"{Api}/finance/expenses",
            new { amount = 300, date = "2026-11-04", category = "Hosting & servers", payee = "MonsterASP" }), HttpStatusCode.Created);
        await ConsoleApi.JsonAsync(await c.PutAsJsonAsync($"{Api}/finance/budgets/2026-11", new { incomeTarget = 2000, spendingLimit = 250 }));

        var month = await c.GetJsonAsync($"{Api}/finance/summary?m=2026-11");
        Assert.Equal(1700, month.GetProperty("collected").GetDecimal());
        Assert.Equal(1400, month.GetProperty("profit").GetDecimal());
        var names = month.GetProperty("lines").EnumerateArray().Select(l => l.ToString()).ToList();
        Assert.Contains(names, l => l.Contains("Finance Bakery"));
        Assert.Contains(names, l => l.Contains("Owner capital"));
        Assert.Contains(names, l => l.Contains("MonsterASP"));
        Assert.Contains(month.GetProperty("attention").EnumerateArray(), a => a.GetProperty("title").GetString() == "Over the spending limit"
            && a.GetProperty("reason").GetString()!.Contains("$50 more than the $250 limit"));

        // The client's own history notes the payment, under the name it had.
        var stored = await cloud.WithControlDbAsync(db => db.Payments.AsNoTracking().SingleAsync(p => p.ClientId == seeded.ClientId));
        Assert.Equal("Finance Bakery", stored.Payer);
        Assert.Equal(CloudFactory.AdminUser, stored.CreatedBy);
        Assert.Contains(await c.EventsAsync(seeded.ClientId), t => t.Contains("Payment recorded: $1,200"));

        // The export defuses a formula typed into a reference.
        var csv = await c.GetStringAsync($"{Api}/finance/export?m=2026-11");
        Assert.Contains("2026-11-03,In,1200.00,Finance Bakery,Whish Money,Online subscription,\"'=HYPERLINK(\"\"x\"\")\"", csv);
        Assert.Contains("2026-11-04,Out,-300.00,Hosting & servers,MonsterASP", csv);

        // Another month shows none of it, but the balance carries.
        var december = await c.GetJsonAsync($"{Api}/finance/summary?m=2026-12");
        Assert.Equal(0, december.GetProperty("collected").GetDecimal());
        Assert.Equal(0, december.GetProperty("lines").GetArrayLength());
        Assert.Equal(1400, december.GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task A_bad_amount_or_day_is_refused_and_says_why()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);
        var (_, spent) = await ConsoleApi.RefusedAsync(await c.PostAsJsonAsync($"{Api}/finance/expenses",
            new { amount = -5, date = "2026-11-04", category = "Marketing", payee = "Kept payee" }));
        Assert.Contains("Enter the amount spent", spent);

        var (_, future) = await ConsoleApi.RefusedAsync(await c.PostAsJsonAsync($"{Api}/finance/payments", new { payer = "Someone", amount = 10, date = "2027-01-01" }));
        Assert.Contains("cannot be in the future", future);

        var (_, nobody) = await ConsoleApi.RefusedAsync(await c.PostAsJsonAsync($"{Api}/finance/payments", new { amount = 10, date = "2026-11-01" }));
        Assert.Contains("Pick the client who paid", nobody);
    }

    [Fact]
    public async Task Removing_a_client_keeps_its_payments_in_the_books()
    {
        var seeded = await _cloud.SeedSiteAsync(clientName: "Leaving Shop");
        var c = await ConsoleApi.SignedInAsync(_cloud);
        await ConsoleApi.JsonAsync(await c.PostAsJsonAsync($"{Api}/finance/payments", new { clientId = seeded.ClientId, amount = 40, date = "2026-11-02" }), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"{Api}/clients/{seeded.ClientId}")).StatusCode);

        var kept = await _cloud.WithControlDbAsync(db => db.Payments.AsNoTracking().SingleAsync(p => p.Payer == "Leaving Shop"));
        Assert.Null(kept.ClientId);
        Assert.Equal(40, kept.Amount);
        Assert.Contains((await c.GetJsonAsync($"{Api}/finance/payments?from=2026-11-01&to=2026-11-30")).EnumerateArray(),
            p => p.GetProperty("payer").GetString() == "Leaving Shop");
    }

    [Fact]
    public async Task A_running_plan_with_nothing_on_record_is_flagged_and_renewals_due_are_listed()
    {
        // Its own cloud: with other unpaid clients the item would count them instead of naming this one.
        using var cloud = new CloudFactory();
        var seeded = await cloud.SeedSiteAsync(subscriptionMonths: 1, clientName: "Never Paid Market");
        var c = await ConsoleApi.SignedInAsync(cloud);
        var summary = await c.GetJsonAsync($"{Api}/finance/summary");
        Assert.Contains(summary.GetProperty("attention").EnumerateArray(), a => a.GetProperty("title").GetString() == "Never Paid Market has no payment on record"
            && a.GetProperty("clientId").GetInt32() == seeded.ClientId
            && a.GetProperty("portalPath").GetString() == $"/console/clients/{seeded.ClientId}#payments");
        Assert.Contains(summary.GetProperty("renewals").EnumerateArray(), r => r.GetProperty("clientId").GetInt32() == seeded.ClientId);
    }
}
