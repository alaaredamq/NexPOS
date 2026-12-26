using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Tests.Support;
using Xunit;

namespace Cloud.Tests;

/// <summary>The landing page's demo slip: anyone can send one, and only the provider's console can read and follow them up.</summary>
public class DemoRequestTests
{
    private const string Api = "/api/admin/v1";
    private const string Ask = "/api/demo-requests";

    private static async Task<HttpClient> SignedInAsync(CloudFactory cloud)
    {
        var c = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var login = await c.PostAsJsonAsync($"{Api}/auth/login", new { username = CloudFactory.AdminUser, password = CloudFactory.AdminPassword, deviceName = "Test" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"Expected {expected}, got {r.StatusCode}: {body}");
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement.Clone();
    }

    [Fact]
    public async Task A_sent_slip_reaches_the_console_with_a_badge_until_it_is_opened()
    {
        using var cloud = new CloudFactory();
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var admin = await SignedInAsync(cloud);

        var empty = await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"));
        Assert.Equal(0, empty.GetProperty("unseen").GetInt32());
        Assert.Equal(0, empty.GetProperty("latestId").GetInt32());

        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "  A minimarket with two counters, in Hamra ", phone = "+961 70 123 456", name = "Sara", plan = "pro" }),
            HttpStatusCode.Created);

        var list = await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"));
        Assert.Equal(1, list.GetProperty("unseen").GetInt32());
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal("A minimarket with two counters, in Hamra", item.GetProperty("business").GetString());
        Assert.Equal("Sara", item.GetProperty("name").GetString());
        Assert.Equal("Pro", item.GetProperty("plan").GetString());
        Assert.Equal("tel:+96170123456", item.GetProperty("phoneLink").GetString());
        Assert.StartsWith("https://wa.me/96170123456?text=", item.GetProperty("whatsAppLink").GetString());
        Assert.Equal(item.GetProperty("id").GetInt32(), list.GetProperty("latestId").GetInt32());

        // Opening the page clears the badge.
        Assert.Equal(1, (await JsonAsync(await admin.PostAsync($"{Api}/demo-requests/seen", null))).GetProperty("seen").GetInt32());
        Assert.Equal(0, (await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("unseen").GetInt32());

        // Done moves it off the open list; reopening brings it back; delete removes it.
        var id = item.GetProperty("id").GetInt32();
        var done = await JsonAsync(await admin.PutAsJsonAsync($"{Api}/demo-requests/{id}", new { done = true }));
        Assert.NotEqual(JsonValueKind.Null, done.GetProperty("doneAtUtc").ValueKind);
        Assert.Empty((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("items").EnumerateArray());
        Assert.Single((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests?show=done"))).GetProperty("items").EnumerateArray());
        await JsonAsync(await admin.PutAsJsonAsync($"{Api}/demo-requests/{id}", new { done = false }));
        Assert.Single((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Api}/demo-requests/{id}")).StatusCode);
        Assert.Empty((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests?show=all"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"{Api}/demo-requests/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_slip_needs_what_they_sell_and_a_phone_and_bots_are_dropped()
    {
        using var cloud = new CloudFactory();
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var admin = await SignedInAsync(cloud);

        Assert.Equal("business_required", (await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { phone = "70123456" }), HttpStatusCode.BadRequest)).GetProperty("code").GetString());
        Assert.Equal("phone_required", (await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Bakery" }), HttpStatusCode.BadRequest)).GetProperty("code").GetString());
        Assert.Equal("bad_phone", (await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Bakery", phone = "call me" }), HttpStatusCode.BadRequest)).GetProperty("code").GetString());

        // The hidden field: the bot hears "thanks", nothing is kept. An unknown plan is dropped, not stored.
        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Spam", phone = "70123456", website = "http://spam" }), HttpStatusCode.Created);
        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Bakery", phone = "70123456", plan = "Gold" }), HttpStatusCode.Created);
        var item = Assert.Single((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("items").EnumerateArray());
        Assert.Equal("Bakery", item.GetProperty("business").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("plan").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("name").ValueKind);
    }

    [Fact]
    public async Task A_form_post_without_scripting_is_kept_and_sends_the_browser_back()
    {
        using var cloud = new CloudFactory();
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var admin = await SignedInAsync(cloud);

        var sent = await visitor.PostAsync(Ask, new FormUrlEncodedContent(new Dictionary<string, string> { ["business"] = "Pharmacy in Tyre", ["phone"] = "03 123 456", ["website"] = "" }));
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.Equal("/?demo=sent#contact", sent.Headers.Location?.OriginalString);
        var failed = await visitor.PostAsync(Ask, new FormUrlEncodedContent(new Dictionary<string, string> { ["business"] = "Pharmacy", ["phone"] = "" }));
        Assert.Equal("/?demo=failed#contact", failed.Headers.Location?.OriginalString);

        var item = Assert.Single((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("items").EnumerateArray());
        // Typed without a country code, as most shops do: WhatsApp needs it.
        Assert.Equal("03 123 456", item.GetProperty("phone").GetString());
        Assert.StartsWith("https://wa.me/9613123456?text=", item.GetProperty("whatsAppLink").GetString());
    }

    private static CloudFactory WithMail(string alertTo = "me@coduo.test, partner@coduo.test")
    {
        var cloud = new CloudFactory();
        cloud.Settings["Cloud:Mail:Host"] = "smtp.coduo.test";
        cloud.Settings["Cloud:Mail:UserName"] = "alerts@coduo.test";
        cloud.Settings["Cloud:DemoAlertEmails"] = alertTo;
        cloud.Settings["Cloud:PublicUrl"] = "https://coduo.test";
        return cloud;
    }

    [Fact]
    public async Task Each_slip_is_emailed_to_the_provider_when_mail_is_set_up()
    {
        using var cloud = WithMail("me@coduo.test; partner@coduo.test, not-an-address");
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var admin = await SignedInAsync(cloud);

        var status = (await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("email");
        Assert.True(status.GetProperty("on").GetBoolean());
        Assert.Equal(["me@coduo.test", "partner@coduo.test"], status.GetProperty("to").EnumerateArray().Select(e => e.GetString()));

        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "A minimarket with two counters, in Hamra", phone = "+961 70 123 456", name = "Sara", plan = "Pro" }),
            HttpStatusCode.Created);
        var mail = await cloud.Mailbox.NextAsync();
        Assert.Equal(["me@coduo.test", "partner@coduo.test"], mail.To);
        Assert.Equal("Demo request: Sara, A minimarket with two counters, in Hamra", mail.Subject);
        Assert.Contains("+961 70 123 456", mail.Text);
        Assert.Contains("Plan:           Pro", mail.Text);
        Assert.Contains("https://wa.me/96170123456?text=", mail.Text);
        Assert.Contains("tel:+96170123456", mail.Text);
        Assert.Contains("https://coduo.test/console/demos", mail.Text);
        Assert.Contains("Thu 5 Nov 2026, 14:00", mail.Text); // the test clock's noon UTC, in Beirut

        // A bot's slip is not kept, so it is not mailed either.
        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Spam", phone = "70123456", website = "x" }), HttpStatusCode.Created);
        await JsonAsync(await admin.PostAsync($"{Api}/demo-requests/test-email", null));
        Assert.StartsWith("Test: Demo request:", (await cloud.Mailbox.NextAsync()).Subject);
        Assert.Equal(2, cloud.Mailbox.Sent.Count);
    }

    [Fact]
    public async Task A_mail_server_that_refuses_never_loses_the_request()
    {
        using var cloud = WithMail();
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var admin = await SignedInAsync(cloud);
        cloud.Mailbox.Fail = "5.7.0 Authentication Required";

        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Bakery in Saida", phone = "70123456" }), HttpStatusCode.Created);
        Assert.Single((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("items").EnumerateArray());

        var failed = await JsonAsync(await admin.PostAsync($"{Api}/demo-requests/test-email", null), HttpStatusCode.BadGateway);
        Assert.Equal("email_failed", failed.GetProperty("code").GetString());
        Assert.Contains("Authentication Required", failed.GetProperty("message").GetString());

        // Mended: the next slip goes out.
        cloud.Mailbox.Fail = null;
        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Pharmacy in Tyre", phone = "03123456" }), HttpStatusCode.Created);
        var mail = await cloud.Mailbox.NextAsync();
        Assert.Contains("Pharmacy in Tyre", mail.Subject);
        Assert.Contains("https://wa.me/9613123456?text=", mail.Text);
    }

    [Fact]
    public async Task Without_mail_settings_nothing_is_emailed_and_the_console_says_so()
    {
        using var cloud = new CloudFactory();
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var admin = await SignedInAsync(cloud);

        await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Bakery", phone = "70123456" }), HttpStatusCode.Created);
        Assert.False((await JsonAsync(await admin.GetAsync($"{Api}/demo-requests"))).GetProperty("email").GetProperty("on").GetBoolean());
        Assert.Equal("email_off", (await JsonAsync(await admin.PostAsync($"{Api}/demo-requests/test-email", null), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        await Task.Delay(200);
        Assert.Empty(cloud.Mailbox.Sent);
    }

    [Fact]
    public async Task Only_a_signed_in_provider_can_read_them_and_one_address_cannot_flood_the_list()
    {
        using var cloud = new CloudFactory();
        var visitor = cloud.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"{Api}/demo-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsync($"{Api}/demo-requests/seen", null)).StatusCode);

        for (var i = 0; i < 6; i++)
            await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = $"Shop {i}", phone = "70123456" }), HttpStatusCode.Created);
        var limited = await JsonAsync(await visitor.PostAsJsonAsync(Ask, new { business = "Shop 7", phone = "70123456" }), HttpStatusCode.TooManyRequests);
        Assert.Equal("rate_limited", limited.GetProperty("code").GetString());
    }
}
