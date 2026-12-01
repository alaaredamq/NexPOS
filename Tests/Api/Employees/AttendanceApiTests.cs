using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Tests.Api.Catalog;
using Tests.Api.Infrastructure;
using Xunit;

namespace Tests.Api.Employees;

/// <summary>
/// Shifts, the rota and attendance: an employee is put on a shift for a day, comes in late or is absent, and the month adds it up (and the
/// payroll shows the absent days). Clock in / clock out work on today. Each test uses its own employees and days nobody else uses.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AttendanceApiTests : CatalogApiTestBase
{
    public AttendanceApiTests(ApiFactory factory) : base(factory)
    {
    }

    private static async Task<int> EmployeeAsync(HttpClient admin)
    {
        var currency = (await Body(await admin.GetAsync("/api/v1/suppliers/options"))).GetProperty("defaultCurrencyId").GetInt32();
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees", new
        {
            firstName = "Nour",
            lastName = $"A{Guid.NewGuid():N}"[..10],
            monthlySalary = 500m,
            currencyId = currency,
        }));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await Body(response)).GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> ShiftAsync(HttpClient admin, string name, string start, string end)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/shifts", new { name, start, end }));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await Body(response);
    }

    private static async Task RotaAsync(HttpClient admin, int employeeId, string day, int? shiftId)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{employeeId}/rota/{day}", new { shiftId }));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> RecordAsync(HttpClient admin, int employeeId, string day, object body)
    {
        var response = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{employeeId}/attendance/{day}", body));
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await Body(response);
    }

    [Fact]
    public async Task Lateness_absences_and_hours_add_up_in_the_month_and_the_payroll_shows_absent_days()
    {
        var admin = await Admin();
        var id = await EmployeeAsync(admin);
        var morning = (await ShiftAsync(admin, "Morning", "08:00", "16:00")).GetProperty("id").GetInt32();
        var night = await ShiftAsync(admin, "Night", "22:00", "06:00");
        Assert.Equal(480, night.GetProperty("lengthMinutes").GetInt32());

        await RotaAsync(admin, id, "2026-09-07", morning);
        await RotaAsync(admin, id, "2026-09-08", morning);
        await RotaAsync(admin, id, "2026-09-09", morning);
        await RotaAsync(admin, id, "2026-09-10", night.GetProperty("id").GetInt32());

        var late = await RecordAsync(admin, id, "2026-09-07", new { status = "present", clockIn = "08:20", clockOut = "16:00" });
        Assert.Equal(20, late.GetProperty("lateMinutes").GetInt32());
        Assert.Equal(460, late.GetProperty("workedMinutes").GetInt32());
        Assert.Equal("Morning", late.GetProperty("shift").GetProperty("shiftName").GetString());

        await RecordAsync(admin, id, "2026-09-08", new { status = "absent" });
        // 2026-09-09: on the rota, nothing recorded -> missing.

        var overnight = await RecordAsync(admin, id, "2026-09-10", new { status = "present", clockIn = "21:55", clockOut = "06:05" });
        Assert.True(overnight.GetProperty("clockOutNextDay").GetBoolean());
        Assert.Equal(0, overnight.GetProperty("lateMinutes").GetInt32());
        Assert.Equal(490, overnight.GetProperty("workedMinutes").GetInt32());

        var month = (await Body(await admin.GetAsync("/api/v1/employees/attendance/month?month=2026-09"))).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetInt32() == id);
        Assert.Equal(4, month.GetProperty("scheduledDays").GetInt32());
        Assert.Equal(2, month.GetProperty("presentDays").GetInt32());
        Assert.Equal(1, month.GetProperty("absentDays").GetInt32());
        Assert.Equal(1, month.GetProperty("missingDays").GetInt32());
        Assert.Equal(1, month.GetProperty("lateDays").GetInt32());
        Assert.Equal(20, month.GetProperty("lateMinutes").GetInt32());
        Assert.Equal(950, month.GetProperty("workedMinutes").GetInt32());
        Assert.Equal(4 * 480, month.GetProperty("scheduledMinutes").GetInt32());

        var payroll = (await Body(await admin.GetAsync("/api/v1/employees/payroll?month=2026-09"))).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetInt32() == id);
        Assert.Equal(1, payroll.GetProperty("absentDays").GetInt32());

        var days = await Body(await admin.GetAsync($"/api/v1/employees/{id}/attendance?month=2026-09"));
        Assert.Equal(["2026-09-07", "2026-09-08", "2026-09-09", "2026-09-10"], days.EnumerateArray().Select(d => d.GetProperty("day").GetString()));
        Assert.Equal(JsonValueKind.Null, days[2].GetProperty("status").ValueKind);

        // Changing the shift later does not rewrite the rota: the day keeps the times it was given.
        var edit = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/shifts/{morning}", new { name = "Morning", start = "09:00", end = "17:00" }));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var day = (await Body(await admin.GetAsync("/api/v1/employees/attendance?day=2026-09-07"))).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetInt32() == id);
        Assert.Equal("08:00", day.GetProperty("shift").GetProperty("start").GetString());
        Assert.Equal(20, day.GetProperty("lateMinutes").GetInt32());

        // A day off takes them off the rota; clearing a record removes it.
        var off = await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{id}/rota/2026-09-09", new { shiftId = (int?)null }));
        Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/employees/{id}/attendance/2026-09-08"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/employees/{id}/attendance/2026-09-08"))).StatusCode);
        month = (await Body(await admin.GetAsync("/api/v1/employees/attendance/month?month=2026-09"))).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetInt32() == id);
        Assert.Equal(3, month.GetProperty("scheduledDays").GetInt32());
        Assert.Equal(0, month.GetProperty("absentDays").GetInt32());
        Assert.Equal(1, month.GetProperty("missingDays").GetInt32()); // 09-08: still on the rota, nothing recorded now
    }

    [Fact]
    public async Task A_week_of_the_rota_is_copied_onto_another_without_touching_days_already_set()
    {
        var admin = await Admin();
        var a = await EmployeeAsync(admin);
        var b = await EmployeeAsync(admin);
        var shift = (await ShiftAsync(admin, "Copy", "10:00", "18:00")).GetProperty("id").GetInt32();
        var other = (await ShiftAsync(admin, "Other", "12:00", "20:00")).GetProperty("id").GetInt32();

        await RotaAsync(admin, a, "2025-03-03", shift);
        await RotaAsync(admin, a, "2025-03-05", shift);
        await RotaAsync(admin, b, "2025-03-04", shift);
        await RotaAsync(admin, b, "2025-03-11", other); // already set in the target week: kept

        var copied = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/rota/copy-week", new { from = "2025-03-03", to = "2025-03-10" }));
        Assert.Equal(HttpStatusCode.OK, copied.StatusCode);
        Assert.Equal(2, (await Body(copied)).GetProperty("added").GetInt32());

        var rota = await Body(await admin.GetAsync("/api/v1/employees/rota?from=2025-03-10&to=2025-03-16"));
        var entries = rota.EnumerateArray().Select(e => (e.GetProperty("employeeId").GetInt32(), e.GetProperty("day").GetString(), e.GetProperty("shiftId").GetInt32())).ToList();
        Assert.Contains((a, "2025-03-10", shift), entries);
        Assert.Contains((a, "2025-03-12", shift), entries);
        Assert.Contains((b, "2025-03-11", other), entries);

        var again = await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/rota/copy-week", new { from = "2025-03-03", to = "2025-03-10" }));
        Assert.Equal(0, (await Body(again)).GetProperty("added").GetInt32());

        await AssertProblem(await admin.GetAsync("/api/v1/employees/rota?from=2025-01-01&to=2025-06-01"), HttpStatusCode.BadRequest, "bad_range");
    }

    [Fact]
    public async Task Clocking_in_and_out_today()
    {
        var admin = await Admin();
        var id = await EmployeeAsync(admin);

        var clockedIn = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/clock-in"));
        Assert.True(clockedIn.StatusCode == HttpStatusCode.OK, await clockedIn.Content.ReadAsStringAsync());
        var row = await Body(clockedIn);
        Assert.True(row.GetProperty("atWork").GetBoolean());
        Assert.Equal("present", row.GetProperty("status").GetString());

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/clock-in")), HttpStatusCode.BadRequest, "already_clocked_in");

        var today = await Body(await admin.GetAsync("/api/v1/employees/attendance"));
        Assert.True(today.GetProperty("isToday").GetBoolean());
        Assert.True(today.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("employeeId").GetInt32() == id).GetProperty("atWork").GetBoolean());

        var clockedOut = await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/clock-out"));
        Assert.Equal(HttpStatusCode.OK, clockedOut.StatusCode);
        row = await Body(clockedOut);
        Assert.False(row.GetProperty("atWork").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, row.GetProperty("clockOut").ValueKind);

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/clock-out")), HttpStatusCode.BadRequest, "not_clocked_in");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/999999/clock-in"))).StatusCode);
    }

    [Fact]
    public async Task Refusals_come_with_a_code_and_only_staff_managers_see_attendance()
    {
        var admin = await Admin();
        var id = await EmployeeAsync(admin);
        var tomorrow = DateTime.Now.AddDays(1).ToString("yyyy-MM-dd");

        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/shifts", new { name = "Bad", start = "08:00", end = "08:00" })),
            HttpStatusCode.BadRequest, "bad_shift_times");
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Post, "/api/v1/employees/shifts", new { name = "Bad", start = "25:00", end = "08:00" })),
            HttpStatusCode.BadRequest, "bad_time");
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{id}/attendance/{tomorrow}", new { status = "absent" })),
            HttpStatusCode.BadRequest, "future_date");
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{id}/attendance/2026-09-01", new { status = "present" })),
            HttpStatusCode.BadRequest, "clock_in_required");
        await AssertProblem(await admin.SendAsync(Json(HttpMethod.Put, $"/api/v1/employees/{id}/rota/2026-09-01", new { shiftId = 999999 })),
            HttpStatusCode.BadRequest, "unknown_shift");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Json(HttpMethod.Put, "/api/v1/employees/999999/rota/2026-09-01", new { shiftId = (int?)null }))).StatusCode);

        var cashier = await Cashier();
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/v1/employees/attendance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/v1/employees/shifts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.SendAsync(Json(HttpMethod.Post, $"/api/v1/employees/{id}/clock-in"))).StatusCode);
    }

    private static readonly byte[] Pdf = "%PDF-1.4\n%medical report\n"u8.ToArray();

    private static Task<HttpResponseMessage> Upload(HttpClient client, int employeeId, string day, byte[] bytes, string fileName, string? note = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        if (note is not null) form.Add(new StringContent(note), "note");
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/employees/{employeeId}/attendance/{day}/attachments") { Content = form };
        request.Headers.Add("X-NexPOS-Client", "web");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task A_medical_report_is_kept_with_a_sick_day_read_back_and_goes_with_the_day()
    {
        var admin = await Admin();
        var id = await EmployeeAsync(admin);
        const string day = "2026-08-12";

        // Nothing recorded that day yet: there is no day to keep a file with.
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(admin, id, day, Pdf, "report.pdf")).StatusCode);

        await RecordAsync(admin, id, day, new { status = "sick", notes = "Flu" });
        var added = await Upload(admin, id, day, Pdf, @"C:\scans\report.pdf", "Dr. Haddad");
        Assert.True(added.StatusCode == HttpStatusCode.Created, await added.Content.ReadAsStringAsync());
        var file = await Body(added);
        Assert.Equal("report.pdf", file.GetProperty("fileName").GetString());
        Assert.Equal("application/pdf", file.GetProperty("contentType").GetString());
        Assert.Equal("Dr. Haddad", file.GetProperty("note").GetString());

        var bytes = await (await admin.GetAsync(file.GetProperty("url").GetString())).Content.ReadAsByteArrayAsync();
        Assert.Equal(Pdf, bytes);

        // The day shows it has a document; changing the day keeps the document.
        var row = await RecordAsync(admin, id, day, new { status = "sick", notes = "Flu, 3 days" });
        Assert.Equal(1, row.GetProperty("attachmentCount").GetInt32());
        Assert.Single((await Body(await admin.GetAsync($"/api/v1/employees/{id}/attendance/{day}/attachments"))).EnumerateArray());

        // Only pictures and PDFs, recognised by their bytes.
        await AssertProblem(await Upload(admin, id, day, "MZ not a pdf"u8.ToArray(), "report.pdf"), HttpStatusCode.BadRequest, "file_type_not_allowed");
        await AssertProblem(await Upload(admin, id, day, [], "empty.pdf"), HttpStatusCode.BadRequest, "file_empty");

        // Someone who may only look sees the file but cannot add one.
        var cashier = await Cashier();
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(cashier, id, day, Pdf, "x.pdf")).StatusCode);

        // Removing a file, then clearing the day takes its files with it.
        var second = await Body(await Upload(admin, id, day, Pdf, "second.pdf"));
        var removed = await admin.SendAsync(Json(HttpMethod.Delete, second.GetProperty("url").GetString()!));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/employees/{id}/attendance/{day}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(file.GetProperty("url").GetString())).StatusCode);
        await RecordAsync(admin, id, day, new { status = "sick" });
        Assert.Empty((await Body(await admin.GetAsync($"/api/v1/employees/{id}/attendance/{day}/attachments"))).EnumerateArray());
    }
}
