using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Sync;
using Xunit;

namespace Cloud.Tests;

/// <summary>
/// The phone reads the shop's encrypted copy as ciphertext and decrypts it itself. These tests are about what the cloud hands out:
/// only the signed-in owner's own rows, in pages that can be resumed, and never anything it could read.
/// </summary>
public class OwnerEncryptedReadTests : IClassFixture<CloudFactory>
{
    private readonly CloudFactory _cloud;

    public OwnerEncryptedReadTests(CloudFactory cloud) => _cloud = cloud;

    private async Task<(SeededSite Site, HttpClient Owner)> SeedOwnerAsync(string email, string clientName)
    {
        var site = await _cloud.SeedSiteAsync(1, clientName);
        await _cloud.WithControlDbAsync(async db =>
        {
            db.OwnerUsers.Add(new OwnerUser
            {
                ClientId = site.ClientId, SiteId = site.SiteId, Email = email, DisplayName = "Owner",
                PasswordHash = PasswordHasher.Hash("pass-1234-ok"), CreatedAt = _cloud.Clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync();
            return 0;
        });
        var http = _cloud.CreateClient();
        var login = await http.PostAsJsonAsync("/owner/v1/auth/login", new { email, password = "pass-1234-ok" });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (site, http);
    }

    /// <summary>What a till does: encrypts each row with the shop's key and pushes it through the real sync API.</summary>
    private async Task PushAsync(SeededSite site, RowCipher cipher, long from, params (string Table, long Id, string Name)[] rows)
    {
        var changes = rows.Select(r => new SyncChange(r.Table, r.Id, false, null,
            cipher.Encrypt(r.Table, r.Id, new Dictionary<string, object?> { ["Name"] = r.Name }))).ToList();
        var batch = new SyncBatch("", from, from + rows.Length, from == 0, changes);
        var response = await _cloud.DeviceClient(site.Token).PostAsJsonAsync("api/sync/push", batch, SyncWire.Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static JsonElement[] Rows(JsonElement page) => page.GetProperty("rows").EnumerateArray().ToArray();

    [Fact]
    public async Task Reading_encrypted_rows_needs_a_sign_in()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _cloud.CreateClient().GetAsync("/owner/v1/rows?table=Products")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _cloud.CreateClient().GetAsync("/owner/v1/row-ids?table=Products")).StatusCode);
    }

    [Fact]
    public async Task The_owner_gets_back_ciphertext_that_only_the_shops_key_opens()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("rows1@shop.test", "Rows One");
        await PushAsync(owner.Site, key.Cipher(), 0, ("Products", 7, "Zaatar Manakish"));

        var page = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Products");

        var row = Assert.Single(Rows(page));
        var payload = row.GetProperty("payload").GetString()!;
        Assert.Equal(7, row.GetProperty("id").GetInt32());
        Assert.StartsWith("e1.", payload);
        Assert.DoesNotContain("Zaatar", payload);
        Assert.Equal("Zaatar Manakish", key.Cipher().Decrypt("Products", 7, payload)["Name"] is JsonElement name ? name.GetString() : null);
        Assert.False(page.GetProperty("hasMore").GetBoolean());
        Assert.True(page.TryGetProperty("asOfUtc", out _), "every read says how fresh it is");
    }

    [Fact]
    public async Task A_big_table_comes_in_pages_that_resume_where_the_last_one_stopped()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("rows2@shop.test", "Rows Two");
        await PushAsync(owner.Site, key.Cipher(), 0, Enumerable.Range(1, 5).Select(i => ("Products", (long)i, $"P{i}")).ToArray());

        var seen = new List<int>();
        string? cursor = null;
        var pages = 0;
        while (true)
        {
            var url = "/owner/v1/rows?table=Products&limit=2" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            var page = await owner.Owner.GetFromJsonAsync<JsonElement>(url);
            seen.AddRange(Rows(page).Select(r => r.GetProperty("id").GetInt32()));
            pages++;
            cursor = page.GetProperty("nextCursor").GetString();
            if (!page.GetProperty("hasMore").GetBoolean()) break;
            Assert.True(pages < 10, "paging did not end");
        }

        Assert.Equal([1, 2, 3, 4, 5], seen.Order().ToArray());
        Assert.Equal(3, pages);

        // Asking again from the last cursor returns nothing new, and hands the same cursor back.
        var after = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Products&cursor=" + Uri.EscapeDataString(cursor!));
        Assert.Empty(Rows(after));
        Assert.Equal(cursor, after.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task A_growing_table_reads_newest_first_a_page_at_a_time_and_says_where_to_ask_for_changes()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("rows-newest@shop.test", "Rows Newest");
        await PushAsync(owner.Site, key.Cipher(), 0, Enumerable.Range(1, 5).Select(i => ("Receipts", (long)i, $"R{i}")).ToArray());

        var first = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Receipts&newest=true&limit=2");
        Assert.Equal([5, 4], Rows(first).Select(r => r.GetProperty("id").GetInt32()).ToArray());
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        var changes = first.GetProperty("changesCursor").GetString()!;

        var second = await owner.Owner.GetFromJsonAsync<JsonElement>($"/owner/v1/rows?table=Receipts&newest=true&limit=2&before={first.GetProperty("nextBefore").GetInt64()}");
        Assert.Equal([3, 2], Rows(second).Select(r => r.GetProperty("id").GetInt32()).ToArray());
        var third = await owner.Owner.GetFromJsonAsync<JsonElement>($"/owner/v1/rows?table=Receipts&newest=true&limit=2&before={second.GetProperty("nextBefore").GetInt64()}");
        Assert.Equal([1], Rows(third).Select(r => r.GetProperty("id").GetInt32()).ToArray());
        Assert.False(third.GetProperty("hasMore").GetBoolean());

        // Later: a new receipt and a void of an old one. The changes cursor returns just those two, not the history.
        await Task.Delay(5);
        await PushAsync(owner.Site, key.Cipher(), 5, ("Receipts", 6, "R6"), ("Receipts", 2, "R2 void"));
        var since = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Receipts&cursor=" + Uri.EscapeDataString(changes));
        Assert.Equal([2, 6], Rows(since).Select(r => r.GetProperty("id").GetInt32()).Order().ToArray());
    }

    [Fact]
    public async Task A_row_changed_after_the_cursor_is_returned_again()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("rows3@shop.test", "Rows Three");
        await PushAsync(owner.Site, key.Cipher(), 0, ("Products", 1, "Old name"));
        var first = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Products");
        var cursor = first.GetProperty("nextCursor").GetString()!;

        await Task.Delay(5); // arrival times must differ
        await PushAsync(owner.Site, key.Cipher(), 1, ("Products", 1, "New name"));
        var changed = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Products&cursor=" + Uri.EscapeDataString(cursor));

        var row = Assert.Single(Rows(changed));
        Assert.Equal("New name", ((JsonElement)key.Cipher().Decrypt("Products", 1, row.GetProperty("payload").GetString()!)["Name"]!).GetString());
    }

    [Fact]
    public async Task Row_ids_let_the_phone_forget_what_the_shop_deleted()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("rows4@shop.test", "Rows Four");
        await PushAsync(owner.Site, key.Cipher(), 0, ("Customers", 1, "A"), ("Customers", 2, "B"), ("Products", 9, "Other table"));
        var delete = new SyncBatch("", 3, 4, false, [new SyncChange("Customers", 1, true, null)]);
        Assert.Equal(HttpStatusCode.OK, (await _cloud.DeviceClient(owner.Site.Token).PostAsJsonAsync("api/sync/push", delete, SyncWire.Json)).StatusCode);

        var ids = await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/row-ids?table=Customers");

        Assert.Equal([2], ids.GetProperty("ids").EnumerateArray().Select(i => i.GetInt32()).ToArray());
    }

    [Fact]
    public async Task An_owner_only_ever_gets_their_own_shops_rows()
    {
        var key = DataKey.Generate();
        var alice = await SeedOwnerAsync("alice-rows@shop.test", "Alice Rows");
        var bob = await SeedOwnerAsync("bob-rows@shop.test", "Bob Rows");
        await PushAsync(alice.Site, key.Cipher(), 0, ("Products", 1, "Alices product"));

        var bobs = await bob.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/rows?table=Products");
        var bobIds = await bob.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/row-ids?table=Products");

        Assert.Empty(Rows(bobs));
        Assert.Empty(bobIds.GetProperty("ids").EnumerateArray());
    }

    [Fact]
    public async Task A_missing_table_or_a_made_up_cursor_is_a_clear_refusal_not_a_crash()
    {
        var owner = await SeedOwnerAsync("rows5@shop.test", "Rows Five");

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Owner.GetAsync("/owner/v1/rows")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Owner.GetAsync("/owner/v1/rows?table=Products&cursor=garbage")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Owner.GetAsync("/owner/v1/row-ids")).StatusCode);
    }

    [Fact]
    public async Task A_table_name_cannot_be_used_to_reach_other_data()
    {
        var owner = await SeedOwnerAsync("rows6@shop.test", "Rows Six");

        var page = await owner.Owner.GetAsync("/owner/v1/rows?table=" + Uri.EscapeDataString("Products' OR '1'='1"));

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Empty(Rows(await page.Content.ReadFromJsonAsync<JsonElement>()));
    }

    [Fact]
    public async Task Reading_encrypted_rows_stops_when_the_plan_has_lapsed()
    {
        var owner = await SeedOwnerAsync("rows7@shop.test", "Rows Seven");
        Assert.Equal(HttpStatusCode.OK, (await owner.Owner.GetAsync("/owner/v1/rows?table=Products")).StatusCode);

        await _cloud.WithControlDbAsync(async db =>
        {
            var subscription = db.Subscriptions.First(s => s.ClientId == owner.Site.ClientId);
            subscription.ExpiresAt = _cloud.Clock.GetUtcNow().UtcDateTime.AddDays(-30);
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.Equal(HttpStatusCode.PaymentRequired, (await owner.Owner.GetAsync("/owner/v1/rows?table=Products")).StatusCode);
    }

    // ---- POST /read: everything the owner site needs in one trip ----

    private static async Task<JsonElement> ReadAsync(HttpClient http, params object[] reads)
    {
        var response = await http.PostAsJsonAsync("/owner/v1/read", new { reads });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static int[] Ids(JsonElement result) => result.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToArray();

    [Fact]
    public async Task One_trip_reads_many_tables_and_says_who_is_signed_in()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("many1@shop.test", "Many One");
        await PushAsync(owner.Site, key.Cipher(), 0, ("Products", 1, "P1"), ("Products", 2, "P2"), ("Receipts", 1, "R1"), ("Receipts", 2, "R2"), ("Receipts", 3, "R3"));

        var answer = await ReadAsync(owner.Owner,
            new { table = "Products", count = true },
            new { table = "Receipts", newest = true, limit = 2, count = true, countFrom = 2 },
            new { table = "Customers", count = true },
            new { table = "Products", ids = true });
        var results = answer.GetProperty("results").EnumerateArray().ToArray();

        Assert.Equal([1, 2], Ids(results[0]));
        Assert.Equal(2, results[0].GetProperty("count").GetInt32());
        Assert.StartsWith("e1.", results[0].GetProperty("rows")[0].GetProperty("payload").GetString());
        Assert.Equal([3, 2], Ids(results[1]));
        Assert.True(results[1].GetProperty("hasMore").GetBoolean());
        Assert.Equal(2, results[1].GetProperty("nextBefore").GetInt32());
        Assert.Equal(2, results[1].GetProperty("count").GetInt32()); // only receipts 2 and up
        Assert.Empty(Ids(results[2]));
        Assert.Equal([1, 2], results[3].GetProperty("ids").EnumerateArray().Select(i => i.GetInt32()).ToArray());
        Assert.Equal((await owner.Owner.GetFromJsonAsync<JsonElement>("/owner/v1/me")).ToString(), answer.GetProperty("me").ToString());
        Assert.True(answer.TryGetProperty("asOfUtc", out _), "every read says how fresh it is");
    }

    [Fact]
    public async Task Reading_again_from_the_cursors_brings_only_what_changed_and_a_count_that_shows_deletions()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("many2@shop.test", "Many Two");
        await PushAsync(owner.Site, key.Cipher(), 0, ("Products", 1, "P1"), ("Products", 2, "P2"), ("Products", 3, "P3"), ("Receipts", 1, "R1"));
        var first = (await ReadAsync(owner.Owner, new { table = "Products" }, new { table = "Receipts", newest = true })).GetProperty("results");
        var products = first[0].GetProperty("nextCursor").GetString();
        var receipts = first[1].GetProperty("changesCursor").GetString();

        var same = (await ReadAsync(owner.Owner, new { table = "Products", cursor = products, count = true }, new { table = "Receipts", cursor = receipts })).GetProperty("results");
        Assert.Empty(Ids(same[0]));
        Assert.Equal(products, same[0].GetProperty("nextCursor").GetString());
        Assert.Equal(3, same[0].GetProperty("count").GetInt32());
        Assert.Empty(Ids(same[1]));

        await Task.Delay(5); // arrival times must differ
        await PushAsync(owner.Site, key.Cipher(), 4, ("Products", 2, "P2 renamed"), ("Receipts", 2, "R2"));
        var delete = new SyncBatch("", 6, 7, false, [new SyncChange("Products", 1, true, null)]);
        Assert.Equal(HttpStatusCode.OK, (await _cloud.DeviceClient(owner.Site.Token).PostAsJsonAsync("api/sync/push", delete, SyncWire.Json)).StatusCode);

        var later = (await ReadAsync(owner.Owner, new { table = "Products", cursor = products, count = true }, new { table = "Receipts", cursor = receipts })).GetProperty("results");
        Assert.Equal([2], Ids(later[0]));
        Assert.Equal(2, later[0].GetProperty("count").GetInt32()); // the browser holds three: one was deleted
        Assert.Equal([2], Ids(later[1]));
    }

    [Fact]
    public async Task Reading_many_is_refused_like_reading_one()
    {
        var one = new { reads = new object[] { new { table = "Products" } } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await _cloud.CreateClient().PostAsJsonAsync("/owner/v1/read", one)).StatusCode);

        var owner = await SeedOwnerAsync("many3@shop.test", "Many Three");
        foreach (var bad in new object[]
                 {
                     new { reads = new object[] { new { table = "" } } },
                     new { reads = new object[] { new { table = "Products", cursor = "garbage" } } },
                     new { reads = Enumerable.Repeat<object>(new { table = "Products" }, 41).ToArray() },
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Owner.PostAsJsonAsync("/owner/v1/read", bad)).StatusCode);

        await _cloud.WithControlDbAsync(async db =>
        {
            db.Subscriptions.First(s => s.ClientId == owner.Site.ClientId).ExpiresAt = _cloud.Clock.GetUtcNow().UtcDateTime.AddDays(-30);
            await db.SaveChangesAsync();
            return 0;
        });
        Assert.Equal(HttpStatusCode.PaymentRequired, (await owner.Owner.PostAsJsonAsync("/owner/v1/read", one)).StatusCode);
    }

    [Fact]
    public async Task Rows_travel_compressed_but_sign_in_answers_do_not()
    {
        var key = DataKey.Generate();
        var owner = await SeedOwnerAsync("many4@shop.test", "Many Four");
        await PushAsync(owner.Site, key.Cipher(), 0, Enumerable.Range(1, 50).Select(i => ("Products", (long)i, $"P{i}")).ToArray());
        owner.Owner.DefaultRequestHeaders.AcceptEncoding.ParseAdd("br");

        var read = await owner.Owner.PostAsJsonAsync("/owner/v1/read", new { reads = new object[] { new { table = "Products" } } });
        var login = await owner.Owner.PostAsJsonAsync("/owner/v1/auth/login", new { email = "many4@shop.test", password = "pass-1234-ok" });

        Assert.Equal(["br"], read.Content.Headers.ContentEncoding);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Empty(login.Content.Headers.ContentEncoding);
    }
}
