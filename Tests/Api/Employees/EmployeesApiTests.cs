using System.Net;
using System.Text.Json;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Xunit;

namespace Tests.Api.Employees;

/// <summary>
/// Employees and their pay: an advance, a salary and a bonus are paid as "Salaries" expenses (so they leave the drawer / wallet and count in
/// profit and loss), a deduction moves no money, and the month's payroll says what is due, paid and left. Each test uses a month of its own
/// and its own employee.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EmployeesApiTests : CatalogApiTestBase
{
    public EmployeesApiTests(ApiFactory factory) : base(factory)
    {
    }

    private static async Task<int> CurrencyAsync(HttpClient admin)
        => (await Body(await admin.GetAsync("/api/v1/suppliers/options"))).GetProperty("defaultCurrencyId").GetInt32();

    private static async Task<int> EmployeeAsync(HttpClient admin, decimal salary)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees", new
        {
            firstName = "Rami",
            lastName = $"T{Guid.NewGuid():N}"[..10],
            position = "Cashier",
            monthlySalary = salary,
            currencyId = await CurrencyAsync(admin),
        }));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> PayAsync(HttpClient admin, int id, string type, decimal amount, string month, string paidFrom = "other")
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/payments", new { type, month, amount, paidFrom, notes = "test" }));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await Body(response);
    }

    private static async Task<JsonElement> RowAsync(HttpClient admin, int id, string month)
        => (await Body(await admin.GetAsync($"/api/v1/employees/payroll?month={month}"))).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetInt32() == id);

    [Fact]
    public async Task Advances_salary_bonus_and_deduction_make_the_months_payroll_and_money_paid_is_an_expense()
    {
        var admin = await Admin();
        var id = await EmployeeAsync(admin, 600m);
        const string month = "2026-10";

        var advance = await PayAsync(admin, id, "advance", 100m, month);
        await PayAsync(admin, id, "bonus", 50m, month);
        var deduction = await PayAsync(admin, id, "deduction", 30m, month);
        Assert.Equal(JsonValueKind.Null, deduction.GetProperty("expenseId").ValueKind); // no money moved

        var row = await RowAsync(admin, id, month);
        Assert.Equal(620m, row.GetProperty("due").GetDecimal()); // 600 + 50 - 30
        Assert.Equal(100m, row.GetProperty("paid").GetDecimal());
        Assert.Equal(520m, row.GetProperty("left").GetDecimal());

        await PayAsync(admin, id, "salary", 520m, month);
        Assert.Equal(0m, (await RowAsync(admin, id, month)).GetProperty("left").GetDecimal());

        // The advance is a "Salaries" expense paid to the employee.
        var expense = await Body(await admin.GetAsync($"/api/v1/expenses/{advance.GetProperty("expenseId").GetInt32()}"));
        Assert.Equal("Salaries", expense.GetProperty("category").GetString());
        Assert.StartsWith("Rami", expense.GetProperty("payee").GetString());
        Assert.Equal(100m, expense.GetProperty("amount").GetDecimal());

        // Cancelling the advance takes it out of the payroll and cancels its expense.
        var cancelled = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/payments/{advance.GetProperty("id").GetInt32()}/cancel"));
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal(100m, (await RowAsync(admin, id, month)).GetProperty("left").GetDecimal());
        Assert.Equal("cancelled", (await Body(await admin.GetAsync($"/api/v1/expenses/{advance.GetProperty("expenseId").GetInt32()}"))).GetProperty("status").GetString(), ignoreCase: true);

        var lines = await Body(await admin.GetAsync($"/api/v1/employees/{id}/payments?month={month}"));
        Assert.Equal(4, lines.GetArrayLength());
    }

    [Fact]
    public async Task Refusals_come_with_a_code()
    {
        var admin = await Admin();
        var id = await EmployeeAsync(admin, 400m);

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/payments", new { type = "salary", month = "2026-13", amount = 10m })),
            HttpStatusCode.BadRequest, "bad_month");
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/payments",
            new { type = "advance", month = "2026-10", amount = 10m, day = DateTime.Now.AddDays(2).ToString("yyyy-MM-dd"), paidFrom = "other" })),
            HttpStatusCode.BadRequest, "future_date");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/999999/payments", new { type = "salary", month = "2026-10", amount = 10m }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees", new { firstName = "", monthlySalary = 1m, currencyId = 1 }))).StatusCode);
    }

    [Fact]
    public async Task Only_people_with_the_employee_permissions_see_or_pay_staff()
    {
        var cashier = await Cashier();
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/v1/employees/payroll")).StatusCode);

        var admin = await Admin();
        var id = await EmployeeAsync(admin, 300m);
        var list = await Body(await admin.GetAsync("/api/v1/employees"));
        Assert.Contains(list.EnumerateArray(), e => e.GetProperty("id").GetInt32() == id);

        var updated = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{id}",
            new { firstName = "Rami", lastName = "Left", monthlySalary = 300m, currencyId = await CurrencyAsync(admin), isActive = false }));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.DoesNotContain((await Body(await admin.GetAsync("/api/v1/employees"))).EnumerateArray(), e => e.GetProperty("id").GetInt32() == id);
        Assert.Contains((await Body(await admin.GetAsync("/api/v1/employees?includeInactive=true"))).EnumerateArray(), e => e.GetProperty("id").GetInt32() == id);
    }

    [Fact]
    public async Task An_employee_can_be_linked_to_one_app_login_or_none()
    {
        var admin = await Admin();
        var currencyId = await CurrencyAsync(admin);
        var first = await EmployeeAsync(admin, 500m);
        var second = await EmployeeAsync(admin, 500m);

        Assert.Equal(HttpStatusCode.Forbidden, (await (await Cashier()).GetAsync("/api/v1/employees/user-options")).StatusCode);
        var options = await Body(await admin.GetAsync("/api/v1/employees/user-options"));
        var sara = options.EnumerateArray().Single(u => u.GetProperty("username").GetString() == ApiFactory.CashierUser).GetProperty("id").GetInt32();

        object Request(int? userId) => new { firstName = "Rami", lastName = "Linked", monthlySalary = 500m, currencyId, userId };
        var linked = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{first}", Request(sara)));
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        var dto = await Body(linked);
        Assert.Equal(sara, dto.GetProperty("userId").GetInt32());
        Assert.Equal(ApiFactory.CashierUser, dto.GetProperty("username").GetString());
        Assert.Equal("Cashier", dto.GetProperty("userRole").GetString());

        var option = (await Body(await admin.GetAsync("/api/v1/employees/user-options"))).EnumerateArray().Single(u => u.GetProperty("id").GetInt32() == sara);
        Assert.Equal(first, option.GetProperty("employeeId").GetInt32());

        // One login, one employee.
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{second}", Request(sara))), HttpStatusCode.BadRequest, "user_taken");
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{second}", Request(999999))), HttpStatusCode.BadRequest, "unknown_user");

        // Null unlinks.
        var unlinked = await Body(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{first}", Request(null))));
        Assert.Equal(JsonValueKind.Null, unlinked.GetProperty("userId").ValueKind);
    }
}
