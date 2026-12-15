using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cloud.Tests;

/// <summary>
/// One subscription, Online, covers the cloud copy, the phone app and the online menu. A client can buy only the menu ("Online menu only":
/// months, no POS, no branch, no licence), and every client's public menu goes offline when its Online months (and grace week) run out.
/// </summary>
public class MenuOnlyClientTests
{
    private const string Api = "/api/admin/v1";
    private const string Password = "pass-1234-ok";

    private static async Task<HttpClient> ApiAsync(CloudFactory cloud)
    {
        var c = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var login = await c.PostAsJsonAsync($"{Api}/auth/login", new { username = CloudFactory.AdminUser, password = CloudFactory.AdminPassword });
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        return c;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"Expected {expected}, got {r.StatusCode}: {body}");
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>The owner's login for <paramref name="clientId"/>, signed in on the owner website.</summary>
    private static async Task<HttpClient> OwnerAsync(CloudFactory cloud, int clientId, string stem)
    {
        await cloud.WithControlDbAsync(async db =>
        {
            // As the migration and the console do: the login of a client's only branch belongs to it; a menu-only client's has none.
            var only = await db.Sites.Where(s => s.ClientId == clientId).Select(s => (Guid?)s.Id).SingleOrDefaultAsync();
            db.OwnerUsers.Add(new OwnerUser
            {
                ClientId = clientId, SiteId = only, Email = $"owner@{stem}.test", DisplayName = "Owner", PasswordHash = PasswordHasher.Hash(Password),
                CreatedAt = cloud.Clock.GetUtcNow().UtcDateTime, Permissions = (int)OwnerRoles.For("owner"),
            });
            return await db.SaveChangesAsync();
        });
        return await SignInAsync(cloud, stem);
    }

    /// <summary>A fresh sign-in (a session does not last the year the tests jump over).</summary>
    private static async Task<HttpClient> SignInAsync(CloudFactory cloud, string stem)
    {
        var http = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var login = await JsonAsync(await http.PostAsJsonAsync("/owner/v1/auth/login", new { email = $"owner@{stem}.test", password = Password }));
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        return http;
    }

    /// <summary>A published menu with one item, made by the owner; its slug.</summary>
    private static async Task<string> PublishedMenuAsync(HttpClient owner, string title)
    {
        var state = await JsonAsync(await owner.PostAsJsonAsync("/menu/v1/editor", new { title }));
        await JsonAsync(await owner.PostAsJsonAsync("/menu/v1/items", new { name = "Mint lemonade", price = 3m }));
        await JsonAsync(await owner.PutAsJsonAsync("/menu/v1/settings", new { isPublished = true }));
        return state.GetProperty("menu").GetProperty("slug").GetString()!;
    }

    /// <summary>What the console's overview lists for this client: their attention reasons.</summary>
    private static async Task<List<string>> ReasonsAsync(HttpClient app, string client)
        => (await app.AttentionAsync()).Where(a => a.Title == client).Select(a => a.Reason).ToList();

    [Fact]
    public async Task A_menu_only_client_gets_its_Online_time_and_no_branch_or_licence()
    {
        using var cloud = new CloudFactory();
        var app = await ApiAsync(cloud);

        // The menu is part of Online, so it cannot be sold with no end date.
        var (code, message) = await ConsoleApi.RefusedAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Free Lunch Cafe", type = "menu" }));
        Assert.Equal("months_required", code);
        Assert.Contains("Pick the day their Online ends", message);
        Assert.False(await cloud.WithControlDbAsync(db => db.Clients.AnyAsync(x => x.Name == "Free Lunch Cafe")));

        var created = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Juice Corner", type = "menu", until = "2027-11-05" }), HttpStatusCode.Created);
        var id = created.GetProperty("client").GetProperty("id").GetInt32();
        Assert.Equal("menu", created.GetProperty("client").GetProperty("type").GetString());
        Assert.True(created.GetProperty("client").GetProperty("menuLive").GetBoolean());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("siteId").ValueKind);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("link").ValueKind);

        var client = await cloud.WithControlDbAsync(db => db.Clients.Include(x => x.Sites).Include(x => x.Subscription).AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.True(client.HasOnline);
        Assert.False(client.HasPos);
        Assert.Equal(ClientKinds.Menu, ClientKinds.Of(client));
        Assert.Empty(client.Sites);
        Assert.Equal(new DateTime(2027, 11, 5, 21, 59, 59), client.Subscription!.ExpiresAt); // to the end of the day picked, in Beirut
        Assert.Empty(await ReasonsAsync(app, "Juice Corner")); // no "No branch added yet": it has no POS

        // Older apps still send months.
        var made = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Api Menu", type = "menu", months = 6 }), HttpStatusCode.Created);
        Assert.Equal("menu", made.GetProperty("client").GetProperty("type").GetString());
        var none = await app.PostAsJsonAsync($"{Api}/clients", new { name = "Api Free", type = "menu", months = 0 });
        Assert.Equal("months_required", (await ConsoleApi.RefusedAsync(none)).Code);
        // Its phone login is handed over with the owner website, not the POS recovery code it does not have.
        var menuId = made.GetProperty("client").GetProperty("id").GetInt32();
        var login = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients/{menuId}/logins", new { signIn = "menu-owner" }), HttpStatusCode.Created);
        Assert.Contains("/owner", login.GetProperty("message").GetString());
        Assert.DoesNotContain("recovery code", login.GetProperty("message").GetString());
        var reset = await JsonAsync(await app.PostAsync($"{Api}/clients/{menuId}/logins/{login.GetProperty("login").GetProperty("id").GetInt32()}/reset-password", null));
        Assert.DoesNotContain("recovery code", reset.GetProperty("message").GetString());
        var rows = await JsonAsync(await app.GetAsync($"{Api}/clients?filter=menu"));
        Assert.Equal(["Api Menu", "Juice Corner"], rows.EnumerateArray().Select(r => r.GetProperty("name").GetString()).Order().ToArray());
    }

    [Fact]
    public async Task The_menu_goes_offline_when_Online_runs_out_and_comes_back_when_renewed()
    {
        using var cloud = new CloudFactory();
        var app = await ApiAsync(cloud);
        var created = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Sunset Grill", type = "menu", until = "2027-11-05" }), HttpStatusCode.Created);
        var id = created.GetProperty("client").GetProperty("id").GetInt32();
        var owner = await OwnerAsync(cloud, id, "sunset");

        // A menu-only shop has no shop PC: the owner website opens the menu editor.
        Assert.False((await JsonAsync(await owner.GetAsync("/owner/v1/me"))).GetProperty("hasTill").GetBoolean());
        var slug = await PublishedMenuAsync(owner, "Sunset Grill");
        var guest = cloud.CreateClient();
        Assert.Contains("Mint lemonade", await guest.GetStringAsync($"/m/{slug}"));

        // Online ends: during the grace week the menu still answers, and the owner is told when it closes.
        var ends = new DateTime(2027, 11, 5, 21, 59, 59, DateTimeKind.Utc);
        cloud.Clock.Now = ends.AddDays(3);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/m/{slug}")).StatusCode);
        owner = await SignInAsync(cloud, "sunset"); // an expired plan still lets the owner in, to edit and to see why
        app = await ApiAsync(cloud);
        var online = (await JsonAsync(await owner.GetAsync("/menu/v1/editor"))).GetProperty("online");
        Assert.Equal("Grace", online.GetProperty("state").GetString());
        Assert.True(online.GetProperty("menuLive").GetBoolean());
        Assert.Contains(await ReasonsAsync(app, "Sunset Grill"), r => r.Contains("grace week: their menu goes offline"));

        // After the grace week: offline everywhere a guest could reach it. Nothing is deleted and the owner can still edit.
        cloud.Clock.Now = ends.AddDays(SubscriptionRules.GraceDays + 1);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/m/{slug}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/m/{slug}/items?section=0")).StatusCode);
        Assert.DoesNotContain($"/m/{slug}</loc>", await guest.GetStringAsync("/sitemap.xml"));
        var order = await guest.PostAsJsonAsync($"/m/{slug}/orders", new { name = "Guest", lines = new[] { new { id = 1, n = 1 } } });
        Assert.Equal(HttpStatusCode.NotFound, order.StatusCode);

        var editor = await JsonAsync(await owner.GetAsync("/menu/v1/editor"));
        Assert.Equal("Expired", editor.GetProperty("online").GetProperty("state").GetString());
        Assert.False(editor.GetProperty("online").GetProperty("menuLive").GetBoolean());
        await JsonAsync(await owner.PostAsJsonAsync("/menu/v1/items", new { name = "Iced tea", price = 2.5m }));

        app = await ApiAsync(cloud);
        Assert.Contains(await ReasonsAsync(app, "Sunset Grill"), r => r.Contains("their online menu is offline"));
        Assert.False((await JsonAsync(await app.GetAsync($"{Api}/clients/{id}"))).GetProperty("menuLive").GetBoolean());

        // They pay again: a new end date a year on, and the menu is back at once.
        await JsonAsync(await app.PutAsJsonAsync($"{Api}/clients/{id}/subscription", new { until = "2028-11-13" }));
        var html = await guest.GetStringAsync($"/m/{slug}");
        Assert.Contains("Mint lemonade", html);
        Assert.Contains("Iced tea", html);
        Assert.Contains($"/m/{slug}</loc>", await guest.GetStringAsync("/sitemap.xml"));
    }

    [Fact]
    public async Task A_POS_and_Online_client_with_no_Online_time_has_its_menu_offline_and_flagged()
    {
        using var cloud = new CloudFactory();
        var seeded = await cloud.SeedSiteAsync(subscriptionMonths: 0, clientName: "Zero Months Diner");
        var owner = await OwnerAsync(cloud, seeded.ClientId, "zero");
        var slug = await PublishedMenuAsync(owner, "Zero Months Diner");

        Assert.Equal(HttpStatusCode.NotFound, (await cloud.CreateClient().GetAsync($"/m/{slug}")).StatusCode);
        var app = await ApiAsync(cloud);
        Assert.Contains("Online menu offline: no Online time yet", await ReasonsAsync(app, "Zero Months Diner"));

        await JsonAsync(await app.PutAsJsonAsync($"{Api}/clients/{seeded.ClientId}/subscription", new { until = "2027-11-05" }));
        Assert.Equal(HttpStatusCode.OK, (await cloud.CreateClient().GetAsync($"/m/{slug}")).StatusCode);
        Assert.DoesNotContain(await ReasonsAsync(app, "Zero Months Diner"), r => r.StartsWith("Online menu offline"));
    }

    [Fact]
    public async Task A_menu_only_client_that_buys_the_POS_gets_a_branch_and_keeps_its_Online_time()
    {
        using var cloud = new CloudFactory();
        var app = await ApiAsync(cloud);
        var made = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Grows Up Cafe", type = "menu", months = 12 }), HttpStatusCode.Created);
        var id = made.GetProperty("client").GetProperty("id").GetInt32();

        // Online cannot be taken away from a client whose only purchase is the menu.
        var off = await app.PostAsync($"{Api}/clients/{id}/online/disable", null);
        Assert.False(off.IsSuccessStatusCode);
        Assert.Contains("menu_only", await off.Content.ReadAsStringAsync());

        var added = await JsonAsync(await app.PostAsync($"{Api}/clients/{id}/pos/enable", null));
        Assert.Equal("online", added.GetProperty("type").GetString());
        Assert.Contains("/enroll/", added.GetProperty("link").GetProperty("url").GetString());

        var client = await cloud.WithControlDbAsync(db => db.Clients.Include(x => x.Sites).Include(x => x.Subscription).AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(ClientKinds.Online, ClientKinds.Of(client));
        Assert.Single(client.Sites);
        Assert.Equal(cloud.Clock.GetUtcNow().UtcDateTime.AddMonths(12), client.Subscription!.ExpiresAt);
    }

    [Fact]
    public async Task A_POS_and_Online_client_that_only_uses_the_menu_can_be_made_menu_only()
    {
        using var cloud = new CloudFactory();
        var app = await ApiAsync(cloud);

        // An older client, made POS + Online before menu-only existed: its "Main branch" never connected a shop PC.
        var created = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Old Menu Cafe", type = "online", until = "2027-05-05" }), HttpStatusCode.Created);
        var id = created.GetProperty("client").GetProperty("id").GetInt32();

        Assert.Equal("menu", (await JsonAsync(await app.PostAsync($"{Api}/clients/{id}/pos/disable", null))).GetProperty("type").GetString());
        var client = await cloud.WithControlDbAsync(db => db.Clients.Include(x => x.Sites).Include(x => x.Subscription).AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(ClientKinds.Menu, ClientKinds.Of(client));
        Assert.Empty(client.Sites);
        Assert.Equal(new DateTime(2027, 5, 5, 20, 59, 59), client.Subscription!.ExpiresAt); // the end of 5 May in Beirut (UTC+3)
        Assert.Contains(await app.EventsAsync(id), t => t.Contains("now online menu only"));

        // A client whose branch has connected a real shop PC is refused: that branch is removed first, on purpose.
        var seeded = await cloud.SeedSiteAsync(subscriptionMonths: 3, clientName: "Real Till Diner");
        var refused = await app.PostAsync($"{Api}/clients/{seeded.ClientId}/pos/disable", null);
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("pos_connected", await refused.Content.ReadAsStringAsync());
        Assert.True(await cloud.WithControlDbAsync(db => db.Clients.Where(x => x.Id == seeded.ClientId).Select(x => x.HasPos).SingleAsync()));

        await JsonAsync(await app.DeleteAsync($"{Api}/sites/{seeded.SiteId}"), HttpStatusCode.NoContent);
        var done = await JsonAsync(await app.PostAsync($"{Api}/clients/{seeded.ClientId}/pos/disable", null));
        Assert.Equal("menu", done.GetProperty("type").GetString());
    }

    [Fact]
    public async Task A_POS_client_set_up_by_mistake_becomes_menu_only_and_loses_its_unused_branch()
    {
        using var cloud = new CloudFactory();
        var app = await ApiAsync(cloud);
        var made = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Mistaken Bakery", type = "online", months = 6 }), HttpStatusCode.Created);
        var id = made.GetProperty("client").GetProperty("id").GetInt32();
        Assert.Single(await cloud.WithControlDbAsync(db => db.Sites.Where(s => s.ClientId == id).ToListAsync()));

        var r = await JsonAsync(await app.PostAsync($"{Api}/clients/{id}/pos/disable", null));
        Assert.Equal("menu", r.GetProperty("type").GetString());

        var client = await cloud.WithControlDbAsync(db => db.Clients.Include(x => x.Sites).Include(x => x.Subscription).AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(ClientKinds.Menu, ClientKinds.Of(client));
        Assert.Empty(client.Sites);
        Assert.Equal(cloud.Clock.GetUtcNow().UtcDateTime.AddMonths(6), client.Subscription!.ExpiresAt); // older apps still send months
        Assert.Equal("menu", (await JsonAsync(await app.GetAsync($"{Api}/clients/{id}"))).GetProperty("type").GetString());
    }

    [Fact]
    public async Task A_client_whose_branch_connected_cannot_be_made_menu_only()
    {
        using var cloud = new CloudFactory();
        var app = await ApiAsync(cloud);
        var made = await JsonAsync(await app.PostAsJsonAsync($"{Api}/clients", new { name = "Real Till Shop", type = "online", months = 6 }), HttpStatusCode.Created);
        var id = made.GetProperty("client").GetProperty("id").GetInt32();
        await cloud.WithControlDbAsync(db => db.Sites.Where(s => s.ClientId == id)
            .ExecuteUpdateAsync(p => p.SetProperty(s => s.LastSeenAt, cloud.Clock.GetUtcNow().UtcDateTime)));

        var r = await app.PostAsync($"{Api}/clients/{id}/pos/disable", null);
        Assert.False(r.IsSuccessStatusCode);
        Assert.Contains("pos_connected", await r.Content.ReadAsStringAsync());
        var client = await cloud.WithControlDbAsync(db => db.Clients.Include(x => x.Sites).AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(ClientKinds.Online, ClientKinds.Of(client));
        Assert.Single(client.Sites);
    }
}
