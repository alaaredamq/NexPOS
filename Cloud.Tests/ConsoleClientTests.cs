using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Sync;
using Xunit;

namespace Cloud.Tests;

/// <summary>A shop's life as the console runs it: connecting its PC, its Online time, and its phone sign-ins.</summary>
public class ConsoleClientTests : IClassFixture<CloudFactory>
{
    private const string Api = ConsoleApi.Api;
    private readonly CloudFactory _cloud;

    public ConsoleClientTests(CloudFactory cloud) => _cloud = cloud;

    [Fact]
    public async Task Creating_a_client_gives_a_ready_connection_link_that_a_shop_pc_can_use_once()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);

        // 1. One call: the client, its Online time, and (automatically) the branch and its link.
        var created = await ConsoleApi.JsonAsync(await c.PostAsJsonAsync($"{Api}/clients",
            new { name = "Hassan Minimarket", phone = "03 000 000", until = "2027-02-05" }), HttpStatusCode.Created);
        var clientId = created.GetProperty("client").GetProperty("id").GetInt32();
        var siteId = created.GetProperty("siteId").GetGuid();
        var link = created.GetProperty("link").GetProperty("url").GetString()!;
        Assert.Matches(@"^http://localhost/enroll/[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}$", link);

        // 2. Shown once: the branch page says a link is open and when it expires, but never holds the link itself.
        var site = await c.GetJsonAsync($"{Api}/sites/{siteId}");
        Assert.Equal("WaitingForShop", site.GetProperty("site").GetProperty("connection").GetString());
        Assert.NotEqual(default, site.GetProperty("openLink").GetProperty("expiresAtUtc").GetDateTime());
        Assert.DoesNotContain(link[(link.LastIndexOf('/') + 1)..], site.ToString());

        // 3. The shop PC redeems it for a credential, and the branch then shows connected with the machine it reported.
        var enrolled = await _cloud.CreateClient().PostAsJsonAsync("/api/enroll",
            new EnrollRequest(link[(link.LastIndexOf('/') + 1)..], "ABCDE-12345-ABCDE-12345", "SHOP-PC"), SyncWire.Json);
        Assert.Equal(HttpStatusCode.OK, enrolled.StatusCode);
        var token = (await enrolled.Content.ReadFromJsonAsync<EnrollResponse>(SyncWire.Json))!.Token;
        Assert.Equal(HttpStatusCode.OK, (await _cloud.DeviceClient(token).GetAsync("/api/sync/ping")).StatusCode);

        var connected = await c.GetJsonAsync($"{Api}/sites/{siteId}");
        Assert.Equal("Connected", connected.GetProperty("site").GetProperty("connection").GetString());
        Assert.Equal("ABCDE-12345-ABCDE-12345", connected.GetProperty("site").GetProperty("machineId").GetString());
        Assert.DoesNotContain(token, connected.ToString());

        // 4. Only a hash of the token is kept.
        var stored = await _cloud.WithControlDbAsync(db => db.DeviceTokens.AsNoTracking().Where(t => t.SiteId == siteId).ToListAsync());
        Assert.Single(stored);
        Assert.Equal(DeviceTokens.Hash(token), stored[0].TokenHash);

        // 5. Disconnecting revokes the credential at once.
        Assert.Equal("Disconnected", (await ConsoleApi.JsonAsync(await c.PostAsync($"{Api}/sites/{siteId}/disconnect", null)))
            .GetProperty("site").GetProperty("connection").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _cloud.DeviceClient(token).GetAsync("/api/sync/ping")).StatusCode);

        // 6. The client list has it.
        Assert.Contains((await c.GetJsonAsync($"{Api}/clients")).EnumerateArray(), r => r.GetProperty("id").GetInt32() == clientId);
    }

    [Fact]
    public async Task A_new_link_for_an_existing_installation_replaces_the_old_one_and_can_be_cancelled()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);
        var seeded = await _cloud.SeedSiteAsync(clientName: "Relink");

        static string Code(System.Text.Json.JsonElement link) => link.GetProperty("code").GetString()!;
        var first = Code(await ConsoleApi.JsonAsync(await c.PostAsync($"{Api}/sites/{seeded.SiteId}/link", null), HttpStatusCode.Created));
        var second = Code(await ConsoleApi.JsonAsync(await c.PostAsync($"{Api}/sites/{seeded.SiteId}/link", null), HttpStatusCode.Created));
        Assert.NotEqual(first, second);

        var shop = _cloud.CreateClient();
        Assert.Equal(HttpStatusCode.Gone, (await shop.PostAsJsonAsync("/api/enroll", new EnrollRequest(first, null, null), SyncWire.Json)).StatusCode);

        // Cancelling (Disconnect) kills the link that is still open.
        await c.PostAsync($"{Api}/sites/{seeded.SiteId}/disconnect", null);
        Assert.Equal(HttpStatusCode.Gone, (await shop.PostAsJsonAsync("/api/enroll", new EnrollRequest(second, null, null), SyncWire.Json)).StatusCode);
    }

    [Fact]
    public async Task The_advanced_raw_token_replaces_the_old_credential_and_is_shown_once()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);
        var seeded = await _cloud.SeedSiteAsync(clientName: "Manual");

        var token = (await ConsoleApi.JsonAsync(await c.PostAsync($"{Api}/sites/{seeded.SiteId}/token", null), HttpStatusCode.Created)).GetProperty("token").GetString()!;
        Assert.Matches(@"^nxp_[A-Za-z0-9_\-]{43}$", token);
        Assert.DoesNotContain(token, (await c.GetJsonAsync($"{Api}/sites/{seeded.SiteId}")).ToString());
        Assert.Equal(HttpStatusCode.OK, (await _cloud.DeviceClient(token).GetAsync("/api/sync/ping")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _cloud.DeviceClient(seeded.Token).GetAsync("/api/sync/ping")).StatusCode);
    }

    [Fact]
    public async Task The_end_date_suspending_and_deactivating_change_what_their_shop_pc_may_do()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);
        var seeded = await _cloud.SeedSiteAsync(subscriptionMonths: 1, clientName: "Lifecycle");
        var url = $"{Api}/clients/{seeded.ClientId}";

        // The end date is the day picked, to its last second in Beirut (UTC+2 in December).
        await ConsoleApi.JsonAsync(await c.PutAsJsonAsync($"{url}/subscription", new { until = "2027-12-05" }));
        var after = (await _cloud.WithControlDbAsync(db => db.Subscriptions.AsNoTracking().FirstAsync(s => s.ClientId == seeded.ClientId))).ExpiresAt;
        Assert.Equal(new DateTime(2027, 12, 5, 21, 59, 59), after);

        await c.PostAsync($"{url}/subscription/suspend", null);
        Assert.Equal("Suspended", await _cloud.DeviceClient(seeded.Token).PingStatusAsync());

        await c.PostAsync($"{url}/subscription/resume", null);
        Assert.Equal("Active", await _cloud.DeviceClient(seeded.Token).PingStatusAsync());

        await c.PostAsync($"{url}/deactivate", null);
        Assert.Equal(HttpStatusCode.Forbidden, (await _cloud.DeviceClient(seeded.Token).GetAsync("/api/sync/ping")).StatusCode);

        var history = await c.EventsAsync(seeded.ClientId);
        Assert.Contains(history, t => t.StartsWith("Online end date changed from"));
        Assert.Contains(history, t => t.Contains("suspended", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_phone_sign_in_can_be_added_used_blocked_and_removed()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);
        var seeded = await _cloud.SeedSiteAsync(subscriptionMonths: 1, clientName: "Phone sign-ins");
        var url = $"{Api}/clients/{seeded.ClientId}/logins";
        const string email = "portal-owner@shop.test";

        // A too-short password and a sign-in name that is not an email, phone or username are refused; nothing is created.
        await ConsoleApi.RefusedAsync(await c.PostAsJsonAsync(url, new { displayName = "Nadine", signIn = email, password = "short" }));
        await ConsoleApi.RefusedAsync(await c.PostAsJsonAsync(url, new { displayName = "Nadine", signIn = "no body@", password = "long-enough-1" }));
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.OwnerUsers.CountAsync(o => o.ClientId == seeded.ClientId)));

        // The email is stored lower-case, and the owner can sign in to the phone API with it.
        var added = await ConsoleApi.JsonAsync(await c.PostAsJsonAsync(url, new { displayName = "Nadine", signIn = " Portal-Owner@Shop.Test ", password = "long-enough-1" }), HttpStatusCode.Created);
        var ownerId = added.GetProperty("login").GetProperty("id").GetInt32();
        var owner = await _cloud.WithControlDbAsync(db => db.OwnerUsers.AsNoTracking().SingleAsync(o => o.ClientId == seeded.ClientId));
        Assert.Equal(email, owner.Email);

        var phone = _cloud.CreateClient();
        var login = await phone.PostAsJsonAsync("/owner/v1/auth/login", new { email, password = "long-enough-1" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("token").GetString()!;
        phone.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/owner/v1/me")).StatusCode);

        // The same email cannot be added twice, here or for another client.
        Assert.Equal("sign_in_taken", (await ConsoleApi.RefusedAsync(await c.PostAsJsonAsync(url, new { displayName = "Again", signIn = email, password = "long-enough-2" }))).Code);

        // Blocking signs the phone out at once and stops a new sign-in.
        await ConsoleApi.JsonAsync(await c.PutAsJsonAsync($"{url}/{ownerId}", new { isActive = false }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/owner/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _cloud.CreateClient().PostAsJsonAsync("/owner/v1/auth/login", new { email, password = "long-enough-1" })).StatusCode);

        await ConsoleApi.JsonAsync(await c.PutAsJsonAsync($"{url}/{ownerId}", new { isActive = true }));
        Assert.Equal(HttpStatusCode.OK, (await _cloud.CreateClient().PostAsJsonAsync("/owner/v1/auth/login", new { email, password = "long-enough-1" })).StatusCode);

        // Removing the client takes its sign-ins with it (the foreign key is restricted, so this used to be a trap).
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"{Api}/clients/{seeded.ClientId}")).StatusCode);
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.OwnerUsers.CountAsync(o => o.ClientId == seeded.ClientId)));
        Assert.Equal(0, await _cloud.WithControlDbAsync(db => db.Clients.CountAsync(x => x.Id == seeded.ClientId)));
    }
}

internal static class PingExtensions
{
    public static async Task<string> PingStatusAsync(this HttpClient client)
    {
        var response = await client.GetAsync("/api/sync/ping");
        var body = await response.Content.ReadAsStringAsync();
        return Regex.Match(body, "\"subscriptionStatus\":\"(\\w+)\"").Groups[1].Value;
    }
}
