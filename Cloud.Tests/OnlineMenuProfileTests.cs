using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Xunit;

namespace Cloud.Tests;

/// <summary>
/// What a menu says about the shop besides its items: its look (colours, cover), where it is, when it is open, how to reach it,
/// and pictures for its sections.
/// </summary>
public class OnlineMenuProfileTests : IClassFixture<CloudFactory>
{
    private const string Password = "pass-1234-ok";
    private readonly CloudFactory _cloud;

    public OnlineMenuProfileTests(CloudFactory cloud) => _cloud = cloud;

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    private async Task<HttpClient> OwnerAsync(string stem)
    {
        var site = await _cloud.SeedSiteAsync(1, stem);
        await _cloud.WithControlDbAsync(async db =>
        {
            db.OwnerUsers.Add(new OwnerUser
            {
                ClientId = site.ClientId, SiteId = site.SiteId, Email = $"owner@{stem}.test", DisplayName = "owner", PasswordHash = PasswordHasher.Hash(Password),
                CreatedAt = _cloud.Clock.GetUtcNow().UtcDateTime, Permissions = (int)OwnerRoles.For("owner"),
            });
            return await db.SaveChangesAsync();
        });
        var http = _cloud.CreateClient(new() { AllowAutoRedirect = false });
        var login = await http.PostAsJsonAsync("/owner/v1/auth/login", new { email = $"owner@{stem}.test", password = Password });
        login.EnsureSuccessStatusCode();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        return http;
    }

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static readonly string[] AlwaysOpen = Enumerable.Repeat("00:00-00:00", 7).ToArray();

    [Fact]
    public async Task The_shop_puts_its_colours_cover_contacts_and_hours_on_the_menu()
    {
        var owner = await OwnerAsync("profile-a");
        await Ok(owner.PostAsJsonAsync("/menu/v1/editor", new { title = "Sumac & Ember" }));
        var state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new
        {
            isPublished = true, theme = "ember", address = "Hamra Street, Beirut", phone = "+961 1 234 567", whatsApp = "+961 70 123 456",
            instagram = "@sumac.ember", facebook = "https://facebook.com/sumacember", website = "sumac.example", hours = AlwaysOpen,
        }));
        state = await Ok(owner.PutAsync("/menu/v1/cover", new ByteArrayContent(Png)));
        var m = state.GetProperty("menu");
        Assert.Equal("ember", m.GetProperty("theme").GetString());
        Assert.Matches("^/m/img/[0-9a-f]{32}\\.webp$", m.GetProperty("coverUrl").GetString());
        Assert.Equal(7, m.GetProperty("hours").GetArrayLength());
        await Ok(owner.PostAsJsonAsync("/menu/v1/items", new { name = "Grilled halloumi", price = 6 }));

        // Razor writes "+" and "&" in attributes as entities; the browser reads them back, so compare what it reads.
        var html = WebUtility.HtmlDecode(await _cloud.CreateClient().GetStringAsync("/m/" + m.GetProperty("slug").GetString()));
        Assert.Contains("data-theme=\"ember\"", html);
        Assert.Contains("family=Barlow", html); // the theme's heading face
        Assert.Contains("class=\"cover\" src=\"/m/img/", html);
        Assert.Contains("href=\"tel:+9611234567\"", html);
        Assert.Contains("https://wa.me/96170123456", html);
        Assert.Contains("data-wa=\"96170123456\"", html); // the order can be sent there
        Assert.Contains("https://instagram.com/sumac.ember", html);
        Assert.Contains("https://facebook.com/sumacember", html);
        Assert.Contains("https://sumac.example/", html);
        Assert.Contains("https://www.google.com/maps/search/?api=1&query=Hamra%20Street%2C%20Beirut", html);
        Assert.Contains("Open now", html);
        Assert.Contains("Find us", html);
    }

    [Theory]
    [InlineData("03 987 654", "9613987654")]
    [InlineData("76 111 222", "96176111222")]
    [InlineData("3 987 654", "9613987654")]
    [InlineData("70-555 111", "96170555111")]
    [InlineData("+961 71 333 444", "96171333444")]
    [InlineData(" +33 6 12 34 56 78", "33612345678")]
    [InlineData("00961 3 123 456", "9613123456")]
    [InlineData("961 3 123 456", "9613123456")]
    [InlineData("no phone", null)]
    [InlineData("+", null)]
    [InlineData("0", null)]
    [InlineData("00", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void A_whatsapp_number_gets_lebanons_code_when_it_was_typed_without_one(string? typed, string? number)
    {
        Assert.Equal(number, MenuContact.WhatsAppNumber(typed));
        Assert.Equal(number is null ? null : "https://wa.me/" + number, MenuContact.WhatsAppLink(typed));
        Assert.Equal(number is null ? null : "https://wa.me/" + number + "?text=Hello%2C%20you", MenuContact.WhatsAppLink(typed, "Hello, you"));
    }

    [Fact]
    public async Task A_local_whatsapp_number_works_in_the_menus_button_and_for_sending_the_order()
    {
        var owner = await OwnerAsync("profile-wa");
        await Ok(owner.PostAsJsonAsync("/menu/v1/editor", new { title = "Shop WA" }));
        var state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { isPublished = true, whatsApp = "03 987 654" }));
        await Ok(owner.PostAsJsonAsync("/menu/v1/items", new { name = "Manakish", price = 2 }));

        var html = await _cloud.CreateClient().GetStringAsync("/m/" + state.GetProperty("menu").GetProperty("slug").GetString());
        Assert.Contains("href=\"https://wa.me/9613987654\"", html);
        Assert.Contains("data-wa=\"9613987654\"", html);
    }

    [Fact]
    public async Task Contact_details_that_cannot_be_links_are_refused_and_empty_ones_clear()
    {
        var owner = await OwnerAsync("profile-b");
        await Ok(owner.PostAsJsonAsync("/menu/v1/editor", new { title = "Shop B" }));
        foreach (var bad in new object[]
        {
            new { mapUrl = "javascript:alert(1)" }, new { phone = "call me" }, new { instagram = "<b>" }, new { website = "not a site" },
            new { theme = "neon" }, new { hours = new[] { "9-5", "", "", "", "", "", "" } }, new { hours = new[] { "09:00-17:00" } },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync("/menu/v1/settings", bad)).StatusCode);

        await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { phone = "+961 1 234 567", hours = AlwaysOpen }));
        var state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { phone = "", hours = new[] { "", "", "", "", "", "", "" } }));
        Assert.Equal(JsonValueKind.Null, state.GetProperty("menu").GetProperty("phone").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("menu").GetProperty("hours").ValueKind);
    }

    [Fact]
    public async Task A_section_gets_a_picture_and_a_line_under_its_heading()
    {
        var owner = await OwnerAsync("profile-c");
        await Ok(owner.PostAsJsonAsync("/menu/v1/editor", new { title = "Shop C" }));
        var made = await owner.PostAsJsonAsync("/menu/v1/sections", new { name = "Breakfast", description = "Served until noon" });
        made.EnsureSuccessStatusCode();
        var id = int.Parse(made.Headers.GetValues("X-Created-Id").Single());
        var state = await Ok(owner.PutAsync($"/menu/v1/sections/{id}/image", new ByteArrayContent(Png)));
        var section = state.GetProperty("sections").EnumerateArray().Single();
        Assert.Equal("Served until noon", section.GetProperty("description").GetString());
        var pic = section.GetProperty("imageUrl").GetString()!;
        await Ok(owner.PostAsJsonAsync("/menu/v1/items", new { name = "Manakish", price = 2, sectionId = id }));
        state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { isPublished = true }));

        var html = await _cloud.CreateClient().GetStringAsync("/m/" + state.GetProperty("menu").GetProperty("slug").GetString());
        Assert.Contains("class=\"sec has-pic\"", html);
        Assert.Contains($"class=\"sp\" src=\"{pic}\"", html);
        Assert.Contains("Served until noon", html);

        // Or as a small logo before the name instead of a banner.
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/menu/v1/sections/{id}", new { pictureAs = "poster" })).StatusCode);
        state = await Ok(owner.PutAsJsonAsync($"/menu/v1/sections/{id}", new { pictureAs = "icon" }));
        Assert.Equal("icon", state.GetProperty("sections").EnumerateArray().Single().GetProperty("pictureAs").GetString());
        html = await _cloud.CreateClient().GetStringAsync("/m/" + state.GetProperty("menu").GetProperty("slug").GetString());
        Assert.Contains("class=\"sec has-icon\"", html);
        Assert.Contains($"class=\"si\" src=\"{pic}\"", html);

        // Taking the picture off deletes the file.
        await Ok(owner.DeleteAsync($"/menu/v1/sections/{id}/image"));
        Assert.Equal(HttpStatusCode.NotFound, (await _cloud.CreateClient().GetAsync(pic)).StatusCode);
    }

    [Fact]
    public async Task A_section_can_list_its_items_without_their_pictures()
    {
        var owner = await OwnerAsync("profile-nopics");
        await Ok(owner.PostAsJsonAsync("/menu/v1/editor", new { title = "Shop N" }));
        async Task<int> Made(string path, object body)
        {
            var made = await owner.PostAsJsonAsync(path, body);
            made.EnsureSuccessStatusCode();
            return int.Parse(made.Headers.GetValues("X-Created-Id").Single());
        }
        var food = await Made("/menu/v1/sections", new { name = "Food" });
        var extras = await Made("/menu/v1/sections", new { name = "Extras" });
        var zinger = await Made("/menu/v1/items", new { name = "Zinger plate", price = 5, sectionId = food });
        var sauce = await Made("/menu/v1/items", new { name = "Zinger sauce", price = 1, sectionId = extras });
        await Made("/menu/v1/items", new { name = "Pickles", price = 1, sectionId = extras });
        await Ok(owner.PutAsync($"/menu/v1/items/{zinger}/image", new ByteArrayContent(Png)));
        await Ok(owner.PutAsync($"/menu/v1/items/{sauce}/image", new ByteArrayContent(Png)));
        var state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { isPublished = true }));
        var slug = state.GetProperty("menu").GetProperty("slug").GetString();
        JsonElement Section(int id) => state.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("id").GetInt32() == id);
        int Pics(string html) => html.Split("class=\"pic\"").Length - 1;

        // On unless the owner turns it off.
        Assert.True(Section(extras).GetProperty("showItemPictures").GetBoolean());
        Assert.Equal(1, state.GetProperty("noPictureCount").GetInt32());
        var html = await _cloud.CreateClient().GetStringAsync("/m/" + slug);
        Assert.Equal(2, Pics(html));
        Assert.DoesNotContain("no-pic", html);

        state = await Ok(owner.PutAsJsonAsync($"/menu/v1/sections/{extras}", new { showItemPictures = false }));
        Assert.False(Section(extras).GetProperty("showItemPictures").GetBoolean());
        Assert.True(Section(food).GetProperty("showItemPictures").GetBoolean());
        // Pickles has no picture, but none is needed there.
        Assert.Equal(0, state.GetProperty("noPictureCount").GetInt32());
        html = await _cloud.CreateClient().GetStringAsync("/m/" + slug);
        Assert.Equal(1, Pics(html));
        Assert.DoesNotContain("pic blank", html);
        Assert.Contains("class=\"sec no-pics\"", html);

        // A search mixes sections: each item follows its own.
        var found = (await _cloud.CreateClient().GetFromJsonAsync<JsonElement>($"/m/{slug}/items?q=zinger")).GetProperty("items").EnumerateArray()
            .ToDictionary(i => i.GetProperty("id").GetInt32());
        Assert.False(found[zinger].GetProperty("noPicture").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, found[zinger].GetProperty("imageUrl").ValueKind);
        Assert.True(found[sauce].GetProperty("noPicture").GetBoolean());
        Assert.True(!found[sauce].TryGetProperty("imageUrl", out var url) || url.ValueKind == JsonValueKind.Null);

        // Changing something else leaves it off; turning it on brings the pictures back, as they were kept.
        state = await Ok(owner.PutAsJsonAsync($"/menu/v1/sections/{extras}", new { description = "On the side" }));
        Assert.False(Section(extras).GetProperty("showItemPictures").GetBoolean());
        await Ok(owner.PutAsJsonAsync($"/menu/v1/sections/{extras}", new { showItemPictures = true }));
        Assert.Equal(2, Pics(await _cloud.CreateClient().GetStringAsync("/m/" + slug)));
    }

    [Theory]
    [InlineData("2026-11-16 10:00", true, "until 23:00")]   // Monday, inside 09:00-23:00
    [InlineData("2026-11-16 07:30", false, "opens 09:00")]  // Monday, before opening
    [InlineData("2026-11-21 01:30", true, "until 02:00")]   // Saturday 01:30: still Friday night's 18:00-02:00
    [InlineData("2026-11-21 03:00", false, "opens Sunday")] // Saturday is closed: next is Sunday 10:00
    public void Hours_say_whether_the_shop_is_open_and_when_it_opens_next(string at, bool open, string expect)
    {
        // Sunday 10:00-16:00; Monday to Thursday 09:00-23:00; Friday 18:00-02:00; Saturday closed.
        const string hours = "10:00-16:00;09:00-23:00;09:00-23:00;09:00-23:00;09:00-23:00;18:00-02:00;";
        var status = MenuHours.At(hours, DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture))!;
        Assert.Equal(open, status.Open);
        var text = status.Open ? $"until {status.Until:HH\\:mm}" : status.OpensOn == DayOfWeek.Sunday ? "opens Sunday" : $"opens {status.Opens:HH\\:mm}";
        Assert.Equal(expect, text);
    }

    [Theory]
    [InlineData("2026-11-16 10:00", true, "until 12:00")]   // Monday morning
    [InlineData("2026-11-16 12:30", false, "opens 13:00")]  // the lunch break
    [InlineData("2026-11-16 16:30", false, "opens 18:00")]  // between afternoon and evening
    [InlineData("2026-11-16 20:00", true, "until 21:00")]   // the evening
    [InlineData("2026-11-16 21:30", false, "opens 09:00")]  // after closing: tomorrow morning
    public void A_day_can_open_several_times(string at, bool open, string expect)
    {
        // Every day 09:00-12:00, 13:00-16:00 and 18:00-21:00, typed out of order.
        var day = "18:00-21:00, 09:00-12:00,13:00-16:00";
        var (hours, error) = MenuHours.Normalize([day, day, day, day, day, day, day]);
        Assert.Null(error);
        Assert.StartsWith("09:00-12:00,13:00-16:00,18:00-21:00;", hours);
        var status = MenuHours.At(hours, DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture))!;
        Assert.Equal(open, status.Open);
        Assert.Equal(expect, status.Open ? $"until {status.Until:HH\\:mm}" : $"opens {status.Opens:HH\\:mm}");
    }

    [Theory]
    [InlineData("09:00-13:00,12:00-16:00")]                         // the second opens before the first closes
    [InlineData("18:00-02:00,20:00-23:00")]                         // a range past midnight must be the last
    [InlineData("08:00-09:00,10:00-11:00,12:00-13:00,14:00-15:00,16:00-17:00")] // more than four
    public void Overlapping_or_too_many_opening_times_are_refused(string monday)
    {
        var (hours, error) = MenuHours.Normalize(["", monday, "", "", "", "", ""]);
        Assert.Null(hours);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("13:00", "24h", false, "13:00")]
    [InlineData("13:00", "12h", false, "1:00 PM")]
    [InlineData("00:30", "12h", false, "12:30 AM")]
    [InlineData("12:00", "12h", false, "12:00 PM")]
    [InlineData("09:05", "12h", false, "9:05 AM")]
    [InlineData("21:45", "12h", true, "9:45 م")]
    public void Times_are_written_on_the_clock_the_owner_picked(string at, string clock, bool arabic, string expect)
        => Assert.Equal(expect, MenuClocks.Format(TimeOnly.Parse(at, System.Globalization.CultureInfo.InvariantCulture), clock, arabic));

    [Fact]
    public async Task The_owner_picks_the_24_or_12_hour_clock_for_the_menu()
    {
        var owner = await OwnerAsync("profile-clock");
        var state = await Ok(owner.PostAsJsonAsync("/menu/v1/editor", new { title = "Clock Shop" }));
        Assert.Equal("24h", state.GetProperty("menu").GetProperty("clock").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync("/menu/v1/settings", new { clock = "ampm" })).StatusCode);

        var day = "09:00-13:30,18:00-23:00";
        state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { clock = "12h", isPublished = true, hours = new[] { day, day, day, day, day, day, day } }));
        Assert.Equal("12h", state.GetProperty("menu").GetProperty("clock").GetString());
        var html = await _cloud.CreateClient().GetStringAsync("/m/" + state.GetProperty("menu").GetProperty("slug").GetString());
        Assert.Contains("9:00 AM&#x2013;1:30 PM, 6:00 PM&#x2013;11:00 PM", html);
        Assert.DoesNotContain("13:30", html);

        state = await Ok(owner.PutAsJsonAsync("/menu/v1/settings", new { clock = "24h" }));
        html = await _cloud.CreateClient().GetStringAsync("/m/" + state.GetProperty("menu").GetProperty("slug").GetString());
        Assert.Contains("09:00&#x2013;13:30, 18:00&#x2013;23:00", html);
    }
}
