using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cloud.Tests;

/// <summary>The phone logins the provider makes in the console: the sign-in the shop owner uses on the phone.</summary>
public class PhoneLoginPortalTests : IClassFixture<CloudFactory>
{
    private const string Api = ConsoleApi.Api;
    private readonly CloudFactory _cloud;

    public PhoneLoginPortalTests(CloudFactory cloud) => _cloud = cloud;

    private Task<HttpClient> AdminAsync() => ConsoleApi.SignedInAsync(_cloud);

    private static Task<HttpResponseMessage> AddAsync(HttpClient admin, int clientId, string signIn, string password = "", string displayName = "", string? role = null)
        => admin.PostAsJsonAsync($"{Api}/clients/{clientId}/logins",
            new { signIn, displayName, password = password.Length == 0 ? null : password, role });

    /// <summary>Adds a login and returns what is handed over once: the sign-in name, the password and the message for the owner.</summary>
    private static async Task<(string SignIn, string Password, int Id, string Message, string WhatsApp)> AddedAsync(
        HttpClient admin, int clientId, string signIn, string password = "", string displayName = "", string? role = null)
    {
        var json = await ConsoleApi.JsonAsync(await AddAsync(admin, clientId, signIn, password, displayName, role), HttpStatusCode.Created);
        var login = json.GetProperty("login");
        return (login.GetProperty("signIn").GetString()!, json.GetProperty("password").GetString()!, login.GetProperty("id").GetInt32(),
            json.GetProperty("message").GetString()!, json.GetProperty("whatsAppUrl").GetString()!);
    }

    private async Task<HttpResponseMessage> PhoneLoginAsync(string email, string password)
        => await _cloud.CreateClient().PostAsJsonAsync("/owner/v1/auth/login", new { email, password });

    private async Task<HttpClient> SignedInPhoneAsync(string email, string password)
    {
        var phone = _cloud.CreateClient();
        var login = await phone.PostAsJsonAsync("/owner/v1/auth/login", new { email, password });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return phone;
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}@shop.example";

    [Fact]
    public async Task A_login_is_made_with_the_chosen_role_and_the_phone_is_told_what_it_may_do()
    {
        var site = await _cloud.SeedSiteAsync(clientName: "Roles Minimarket");
        var admin = await AdminAsync();
        var manager = Unique("sam");
        var staff = Unique("rita");
        var plain = Unique("owner");

        await AddedAsync(admin, site.ClientId, manager, "manager-pass-1", "Sam", "manager");
        await AddedAsync(admin, site.ClientId, staff, "staff-pass-001", "Rita", "staff");
        await AddedAsync(admin, site.ClientId, plain, "owner-pass-001", "Owner"); // no role chosen: the owner

        async Task<JsonElement> Me(string email, string password)
            => await (await SignedInPhoneAsync(email, password)).GetFromJsonAsync<JsonElement>("/owner/v1/me");

        Assert.Equal("manager", (await Me(manager, "manager-pass-1")).GetProperty("role").GetString());
        Assert.Equal("staff", (await Me(staff, "staff-pass-001")).GetProperty("role").GetString());
        Assert.Equal("owner", (await Me(plain, "owner-pass-001")).GetProperty("role").GetString());

        var roles = (await admin.GetJsonAsync($"{Api}/clients/{site.ClientId}/logins")).EnumerateArray().Select(l => l.GetProperty("role").GetString()).Order();
        Assert.Equal(["manager", "owner", "staff"], roles);
    }

    [Fact]
    public async Task Changing_a_role_takes_effect_at_once_by_signing_that_phone_out()
    {
        var site = await _cloud.SeedSiteAsync(clientName: "Role Change Shop");
        var admin = await AdminAsync();
        var email = Unique("change");
        var added = await AddedAsync(admin, site.ClientId, email, "change-pass-01", "Chris", "manager");
        var phone = await SignedInPhoneAsync(email, "change-pass-01");
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/owner/v1/me")).StatusCode);

        await ConsoleApi.JsonAsync(await admin.PutAsJsonAsync($"{Api}/clients/{site.ClientId}/logins/{added.Id}", new { role = "staff" }));

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/owner/v1/me")).StatusCode);
        var again = await (await SignedInPhoneAsync(email, "change-pass-01")).GetFromJsonAsync<JsonElement>("/owner/v1/me");
        Assert.Equal("staff", again.GetProperty("role").GetString());
        Assert.Contains(await admin.EventsAsync(site.ClientId), t => t.Contains("role") && t.Contains(email) && t.Contains("staff"));
    }

    [Fact]
    public async Task A_generated_password_is_handed_over_once_and_signs_the_owner_in_on_the_phone()
    {
        var site = await _cloud.SeedSiteAsync(clientName: "Hassan Minimarket");
        var admin = await AdminAsync();
        var email = Unique("hassan");

        var handed = await AddedAsync(admin, site.ClientId, email, displayName: "Hassan");
        Assert.Equal(email, handed.SignIn);
        Assert.True(handed.Password.Length >= 12);
        Assert.DoesNotContain(handed.Password, (await admin.GetJsonAsync($"{Api}/clients/{site.ClientId}/logins")).ToString()); // shown once

        var login = await PhoneLoginAsync(email, handed.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Hassan", body.GetProperty("displayName").GetString());
        Assert.Equal("Hassan Minimarket", body.GetProperty("clientName").GetString());

        // Only a hash is stored, and the history says who got a login but never the password.
        var user = await _cloud.WithControlDbAsync(db => db.OwnerUsers.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.DoesNotContain(handed.Password, user.PasswordHash);
        Assert.StartsWith("v1.", user.PasswordHash);
        var events = await admin.EventsAsync(site.ClientId);
        Assert.Contains(events, t => t.Contains(email));
        Assert.DoesNotContain(events, t => t.Contains(handed.Password));
    }

    [Fact]
    public async Task A_password_the_provider_types_is_kept_and_the_email_is_not_case_sensitive()
    {
        var site = await _cloud.SeedSiteAsync();
        var admin = await AdminAsync();
        var email = Unique("typed");

        await AddedAsync(admin, site.ClientId, email.ToUpperInvariant(), "Sunrise-2026");

        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync(email, "Sunrise-2026")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneLoginAsync(email, "sunrise-2026")).StatusCode);
    }

    [Theory]
    [InlineData("not-an-email@", "longenough1", "Enter an email, a phone number")]
    [InlineData("12345", "longenough1", "Enter an email, a phone number")]
    [InlineData("al", "longenough1", "Enter an email, a phone number")]
    [InlineData("has space", "longenough1", "Enter an email, a phone number")]
    [InlineData("", "longenough1", "Enter an email, a phone number")]
    [InlineData("ok@shop.example", "short", "at least 8")]
    public async Task Bad_input_is_refused_with_a_reason_and_creates_nothing(string email, string password, string reason)
    {
        var site = await _cloud.SeedSiteAsync();
        var admin = await AdminAsync();

        var (_, message) = await ConsoleApi.RefusedAsync(await AddAsync(admin, site.ClientId, email, password));

        Assert.Contains(reason, message);
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.OwnerUsers.CountAsync(u => u.ClientId == site.ClientId)));
    }

    [Fact]
    public async Task One_email_cannot_have_logins_on_two_clients()
    {
        var first = await _cloud.SeedSiteAsync(clientName: "Shop One");
        var second = await _cloud.SeedSiteAsync(clientName: "Shop Two");
        var admin = await AdminAsync();
        var email = Unique("shared");

        await AddedAsync(admin, first.ClientId, email, "first-password-1");
        var (code, message) = await ConsoleApi.RefusedAsync(await AddAsync(admin, second.ClientId, email, "second-password-2"));

        Assert.Equal("sign_in_taken", code);
        Assert.Contains("already has a phone login", message);
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.OwnerUsers.CountAsync(u => u.ClientId == second.ClientId)));
        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync(email, "first-password-1")).StatusCode);
    }

    [Fact]
    public async Task A_login_can_be_a_username_instead_of_an_email()
    {
        var site = await _cloud.SeedSiteAsync();
        var admin = await AdminAsync();
        var username = $"Hassan.K-{Random.Shared.Next(100000, 999999)}";

        var handed = await AddedAsync(admin, site.ClientId, "  " + username + " ", "username-pass-1");

        Assert.Equal(username.ToLowerInvariant(), handed.SignIn);
        var login = await PhoneLoginAsync(username.ToUpperInvariant(), "username-pass-1");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(username.ToLowerInvariant(), (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayName").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneLoginAsync(username, "wrong-pass-1")).StatusCode);
    }

    [Fact]
    public async Task A_login_can_be_a_phone_number_typed_with_or_without_the_country_code()
    {
        var first = await _cloud.SeedSiteAsync(clientName: "Phone Shop One");
        var second = await _cloud.SeedSiteAsync(clientName: "Phone Shop Two");
        var admin = await AdminAsync();
        var line = Random.Shared.Next(1_000_000, 9_999_999).ToString();  // seven digits, like 3 123456 after +961
        var local = "0" + line;                                            // how it is written at home: 03 123456

        var handed = await AddedAsync(admin, first.ClientId, $"{local[..2]} {local[2..5]} {local[5..]}", "phone-pass-01", "Rami");
        Assert.Equal(local, handed.SignIn);  // stored as digits only

        foreach (var typed in new[] { local, $"+961 {line}", $"00961{line}", $"961-{line}", $"({local[..2]}) {local[2..]}" })
            Assert.True((await PhoneLoginAsync(typed, "phone-pass-01")).StatusCode == HttpStatusCode.OK, $"\"{typed}\" should sign in");
        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneLoginAsync(local[..^1], "phone-pass-01")).StatusCode);  // one digit short

        // The same line written another way is still the same login, so a second shop cannot take it.
        var (_, message) = await ConsoleApi.RefusedAsync(await AddAsync(admin, second.ClientId, "+961" + line, "phone-pass-02"));
        Assert.Contains("That phone number already has a phone login", message);
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.OwnerUsers.CountAsync(u => u.ClientId == second.ClientId)));
    }

    [Theory]
    [InlineData("Owner@Shop.Example", "owner@shop.example", OwnerSignIn.Kind.Email)]
    [InlineData("+961 3 123 456", "9613123456", OwnerSignIn.Kind.Phone)]
    [InlineData("00961-3-123456", "9613123456", OwnerSignIn.Kind.Phone)]
    [InlineData("(03) 123.456", "03123456", OwnerSignIn.Kind.Phone)]
    [InlineData(" Hassan_K ", "hassan_k", OwnerSignIn.Kind.Username)]
    [InlineData("shop2026", "shop2026", OwnerSignIn.Kind.Username)]
    public void Sign_in_names_are_stored_in_one_form(string typed, string stored, OwnerSignIn.Kind kind)
        => Assert.Equal((stored, kind), OwnerSignIn.Normalize(typed));

    [Theory]
    [InlineData("")]
    [InlineData("a@")]
    [InlineData("123456")]            // too short for a phone, and a username needs a letter
    [InlineData("1234567890123456")]  // longer than any phone number
    [InlineData("ab")]
    [InlineData("hassan k")]
    [InlineData("حسن")]
    [InlineData("3+123456789")]
    public void Anything_else_is_refused(string typed) => Assert.Null(OwnerSignIn.Normalize(typed));

    [Theory]
    [InlineData("03123456", "9613123456", true)]
    [InlineData("3123456", "03123456", true)]
    [InlineData("70123456", "96170123456", true)]
    [InlineData("03123456", "03123457", false)]
    [InlineData("0123456", "96170123456", false)]  // under seven digits once the 0 goes: too little to match on
    public void Phone_numbers_match_with_or_without_country_code(string a, string b, bool same)
        => Assert.Equal(same, OwnerSignIn.SamePhone(a, b));

    [Fact]
    public async Task Resetting_makes_a_new_password_and_signs_the_phone_out()
    {
        var site = await _cloud.SeedSiteAsync();
        var admin = await AdminAsync();
        var email = Unique("reset");
        var added = await AddedAsync(admin, site.ClientId, email, "old-password-1");
        var phone = await SignedInPhoneAsync(email, "old-password-1");
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/owner/v1/me")).StatusCode);

        var reset = await ConsoleApi.JsonAsync(await admin.PostAsync($"{Api}/clients/{site.ClientId}/logins/{added.Id}/reset-password", null));
        var password = reset.GetProperty("password").GetString()!;

        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneLoginAsync(email, "old-password-1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync(email, password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/owner/v1/me")).StatusCode); // the phone that was signed in is out
    }

    [Fact]
    public async Task Disabling_blocks_the_login_and_signs_the_phone_out_and_enabling_restores_it()
    {
        var site = await _cloud.SeedSiteAsync();
        var admin = await AdminAsync();
        var email = Unique("toggle");
        var added = await AddedAsync(admin, site.ClientId, email, "toggle-password-1");
        var phone = await SignedInPhoneAsync(email, "toggle-password-1");
        var url = $"{Api}/clients/{site.ClientId}/logins/{added.Id}";

        await ConsoleApi.JsonAsync(await admin.PutAsJsonAsync(url, new { isActive = false }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneLoginAsync(email, "toggle-password-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/owner/v1/me")).StatusCode);

        await ConsoleApi.JsonAsync(await admin.PutAsJsonAsync(url, new { isActive = true }));
        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync(email, "toggle-password-1")).StatusCode);
    }

    [Fact]
    public async Task A_login_can_only_be_changed_through_its_own_client()
    {
        var mine = await _cloud.SeedSiteAsync(clientName: "Mine");
        var theirs = await _cloud.SeedSiteAsync(clientName: "Theirs");
        var admin = await AdminAsync();
        var email = Unique("theirs");
        var added = await AddedAsync(admin, theirs.ClientId, email, "theirs-password-1");

        // Naming another client's login under this client's address must not reach it.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{Api}/clients/{mine.ClientId}/logins/{added.Id}/reset-password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Api}/clients/{mine.ClientId}/logins/{added.Id}", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync(email, "theirs-password-1")).StatusCode);
    }

    [Fact]
    public async Task Making_a_phone_login_needs_the_console_sign_in()
    {
        var site = await _cloud.SeedSiteAsync();
        var anonymous = _cloud.CreateClient(new() { AllowAutoRedirect = false });

        var response = await anonymous.PostAsJsonAsync($"{Api}/clients/{site.ClientId}/logins", new { signIn = "x@y.example" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.OwnerUsers.CountAsync(u => u.ClientId == site.ClientId)));
    }

    [Fact]
    public async Task The_hand_over_tells_the_owner_about_the_recovery_code_in_both_languages()
    {
        var site = await _cloud.SeedSiteAsync(clientName: "Recovery Minimarket");
        var admin = await AdminAsync();
        var handed = await AddedAsync(admin, site.ClientId, Unique("rc"), displayName: "Rima");

        Assert.Contains("recovery code", handed.Message);
        Assert.Contains("Settings > Online > Show recovery code", handed.Message);
        // The WhatsApp text carries the same step, in English and Arabic.
        var whatsapp = Uri.UnescapeDataString(handed.WhatsApp);
        Assert.Contains("Show recovery code", whatsapp);
        Assert.Contains("رمز الاسترداد", whatsapp);
    }

    [Fact]
    public async Task A_shop_that_sends_encrypted_data_is_labelled_so_on_its_branch()
    {
        var site = await _cloud.SeedSiteAsync(clientName: "Encrypted Minimarket");
        var admin = await AdminAsync();
        Assert.False((await admin.GetJsonAsync($"{Api}/sites/{site.SiteId}")).GetProperty("data").GetProperty("encrypted").GetBoolean());

        var cipher = Sync.DataKey.Generate().Cipher();
        var batch = new Sync.SyncBatch("", 0, 1, true,
            [new Sync.SyncChange("Customers", 1, false, null, cipher.Encrypt("Customers", 1, new Dictionary<string, object?> { ["FirstName"] = "Hidden" }))]);
        var push = await _cloud.DeviceClient(site.Token).PostAsJsonAsync("api/sync/push", batch, Sync.SyncWire.Json);
        Assert.Equal(HttpStatusCode.OK, push.StatusCode);

        var detail = await admin.GetJsonAsync($"{Api}/sites/{site.SiteId}");
        Assert.True(detail.GetProperty("data").GetProperty("encrypted").GetBoolean());
        Assert.DoesNotContain("Hidden", detail.ToString());
    }
}
