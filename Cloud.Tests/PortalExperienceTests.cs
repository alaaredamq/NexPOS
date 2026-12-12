using System.Net;
using Cloud.Data;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cloud.Tests;

public class PortalExperienceTests : IClassFixture<CloudFactory>
{
    private readonly CloudFactory _cloud;

    public PortalExperienceTests(CloudFactory cloud) => _cloud = cloud;


    // ---- contact is recorded whenever a till is heard from ----

    [Fact]
    public async Task Every_contact_updates_last_seen_and_counts_in_the_current_hour()
    {
        using var factory = new CloudFactory(); // own clock: this test moves time
        var site = await factory.SeedSiteAsync();
        var client = factory.DeviceClient(site.Token);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var hour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);

        await client.GetAsync("/api/sync/ping");
        var seen = await factory.WithControlDbAsync(db => db.Sites.AsNoTracking().Where(s => s.Id == site.SiteId).Select(s => s.LastSeenAt).FirstAsync());
        var firstBeats = await factory.WithControlDbAsync(db => db.SiteHeartbeats.AsNoTracking().Where(h => h.SiteId == site.SiteId).ToListAsync());
        Assert.Equal(now, seen);
        var beat = Assert.Single(firstBeats);
        Assert.Equal(hour, beat.Hour);
        Assert.Equal(1, beat.Contacts);

        // Two minutes later (past the one-a-minute write limit), same hour: the same row counts up.
        factory.Clock.Now = factory.Clock.Now.AddMinutes(2);
        await client.GetAsync("/api/sync/ping");
        var second = await factory.WithControlDbAsync(db => db.SiteHeartbeats.AsNoTracking().Where(h => h.SiteId == site.SiteId).ToListAsync());
        Assert.Equal(2, Assert.Single(second).Contacts);

        // The next hour starts a new row.
        factory.Clock.Now = factory.Clock.Now.AddHours(1);
        await client.GetAsync("/api/sync/ping");
        var third = await factory.WithControlDbAsync(db => db.SiteHeartbeats.AsNoTracking().Where(h => h.SiteId == site.SiteId).ToListAsync());
        Assert.Equal(2, third.Count);
    }

    [Fact]
    public async Task Contact_history_older_than_a_week_is_forgotten()
    {
        var site = await _cloud.SeedSiteAsync();
        var now = _cloud.Clock.GetUtcNow().UtcDateTime;
        var thisHour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        await _cloud.WithControlDbAsync(async db =>
        {
            db.SiteHeartbeats.Add(new SiteHeartbeat { SiteId = site.SiteId, Hour = thisHour.AddDays(-9), Contacts = 5 });
            db.SiteHeartbeats.Add(new SiteHeartbeat { SiteId = site.SiteId, Hour = thisHour.AddDays(-3), Contacts = 4 });
            return await db.SaveChangesAsync();
        });

        await _cloud.DeviceClient(site.Token).GetAsync("/api/sync/ping");

        var rows = await _cloud.WithControlDbAsync(db => db.SiteHeartbeats.AsNoTracking().Where(h => h.SiteId == site.SiteId).ToListAsync());
        Assert.DoesNotContain(rows, r => r.Hour < thisHour.AddDays(-7));
        Assert.Contains(rows, r => r.Contacts == 4); // the 3-day-old row stays
    }

    // ---- what the console is told ----

    [Fact]
    public async Task A_branch_carries_its_24_hour_strip_and_reads_a_quiet_shop_correctly()
    {
        var c = await ConsoleApi.SignedInAsync(_cloud);
        var site = await _cloud.SeedSiteAsync(clientName: "Strip Shop");
        await _cloud.DeviceClient(site.Token).GetAsync("/api/sync/ping");

        var detail = (await c.GetJsonAsync($"{ConsoleApi.Api}/sites/{site.SiteId}")).GetProperty("site");

        var pulse = detail.GetProperty("pulse").EnumerateArray().ToList();
        Assert.Equal(24, pulse.Count);
        Assert.Equal(1, pulse.Count(h => h.GetProperty("contacts").GetInt32() > 0));
        Assert.Equal(1, pulse[^1].GetProperty("contacts").GetInt32()); // this hour, last
        Assert.Equal("Connected", detail.GetProperty("connection").GetString());
        Assert.Equal("Ok", detail.GetProperty("health").GetString());
    }

    [Fact]
    public async Task What_needs_you_is_listed_with_where_it_leads()
    {
        using var factory = new CloudFactory();
        var c = await ConsoleApi.SignedInAsync(factory);
        var lapsed = await factory.SeedSiteAsync(subscriptionMonths: 1, clientName: "Lapsed Grocer");
        await factory.WithControlDbAsync(async db =>
        {
            (await db.Subscriptions.FirstAsync(s => s.ClientId == lapsed.ClientId)).ExpiresAt = factory.Clock.GetUtcNow().UtcDateTime.AddDays(-40);
            return await db.SaveChangesAsync();
        });

        var item = (await c.AttentionAsync()).Single(a => a.Title == "Lapsed Grocer" && a.Reason.StartsWith("Online ended on"));
        Assert.Equal(lapsed.ClientId, item.ClientId);
        Assert.Equal($"/console/clients/{lapsed.ClientId}", item.Path);
        Assert.Contains("attention", (await c.GetJsonAsync($"{ConsoleApi.Api}/clients")).EnumerateArray()
            .Single(r => r.GetProperty("id").GetInt32() == lapsed.ClientId).GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task The_connection_page_a_shop_opens_from_its_link_needs_no_sign_in()
    {
        var enroll = await _cloud.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/enroll/ABCD-EFGH-JKMN");
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);
        var html = await enroll.Content.ReadAsStringAsync();
        Assert.Contains("Connect your Coduo POS", html);
        Assert.DoesNotContain("class=\"rail\"", html); // no provider navigation on a shop's page
    }
}
