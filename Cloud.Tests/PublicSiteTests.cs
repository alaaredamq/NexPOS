using System.Net;
using Cloud.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Cloud.Tests;

/// <summary>The public landing page at "/", and what crawlers are told (robots.txt, sitemap.xml).</summary>
public class PublicSiteTests : IClassFixture<CloudFactory>
{
    private readonly CloudFactory _cloud;

    public PublicSiteTests(CloudFactory cloud) => _cloud = cloud;

    private HttpClient Browser() => _cloud.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = true });

    [Fact]
    public async Task A_visitor_at_the_root_gets_the_landing_page_with_absolute_links()
    {
        var response = await Browser().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Sell in dollars.", html);
        Assert.Contains("id=\"plans\"", html);
        Assert.DoesNotContain("__ORIGIN__", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost/\">", html);
    }

    [Fact]
    public async Task The_root_is_the_landing_page_and_the_provider_console_is_at_console()
    {
        var c = Browser();
        Assert.Contains("Sell in dollars.", await c.GetStringAsync("/"));

        var console = await c.GetAsync("/console");
        Assert.Equal(HttpStatusCode.OK, console.StatusCode);
        var html = await console.Content.ReadAsStringAsync();
        Assert.Contains("<title>Coduo Cloud</title>", html);
        Assert.DoesNotContain("Sell in dollars.", html);
        // Any console address opens the app, which then shows its own page.
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/console/clients/7")).StatusCode);
    }

    [Theory]
    [InlineData("/admin", "/console")]
    [InlineData("/admin/", "/console")]
    [InlineData("/admin/Account/Login?ReturnUrl=%2Fadmin", "/console/login")]
    [InlineData("/admin/Clients/Create", "/console/new")]
    [InlineData("/admin/Clients/Details/7", "/console/clients/7")]
    [InlineData("/admin/clients/details/7#payments", "/console/clients/7")]
    [InlineData("/admin/Sites/Details/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "/console/sites/3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("/admin/Licenses?renew=5", "/console/licences?renew=5")]
    [InlineData("/admin/Finance?m=2026-11", "/console/finance")]
    [InlineData("/admin/Something/Else", "/console")]
    // From before the portal moved under /admin.
    [InlineData("/Account/Login", "/console/login")]
    [InlineData("/Clients/Details/7", "/console/clients/7")]
    [InlineData("/Sites/Details/3f2504e0-4f89-11d3-9a0c-0305e82c3301?x=1", "/console/sites/3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public async Task Old_portal_addresses_open_the_same_place_in_the_console(string oldUrl, string newUrl)
    {
        var response = await Browser().GetAsync(oldUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(newUrl, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_old_portal_takes_no_posts()
    {
        // Nothing answers there now: an address no endpoint claims gets the sign-in policy's JSON 401, never a page or a redirect.
        var response = await Browser().PostAsync("/admin/Account/Login", new FormUrlEncodedContent([new("Username", "admin"), new("Password", "x")]));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    public async Task Till_enrolment_links_stay_at_the_root()
    {
        var response = await Browser().GetAsync("/Enroll");

        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Location?.OriginalString.StartsWith("/admin") ?? false);
    }

    [Fact]
    public async Task The_raw_template_is_never_served_under_its_own_name()
    {
        var response = await Browser().GetAsync("/home/index.html");

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Robots_keeps_crawlers_out_of_the_portal_and_points_at_the_sitemap()
    {
        var robots = await Browser().GetStringAsync("/robots.txt");

        Assert.Contains("User-agent: *", robots);
        foreach (var path in new[] { "/admin", "/owner", "/api/" })
            Assert.Contains($"Disallow: {path}", robots);
        Assert.Contains("Sitemap: http://localhost/sitemap.xml", robots);
    }

    [Fact]
    public async Task Sitemap_lists_the_landing_page()
    {
        var response = await Browser().GetAsync("/sitemap.xml");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);
        var xml = await response.Content.ReadAsStringAsync();
        Assert.Contains("<loc>http://localhost/</loc>", xml);
        Assert.Matches(@"<lastmod>\d{4}-\d{2}-\d{2}</lastmod>", xml);
    }

    [Theory]
    [InlineData("/favicon.ico")]
    [InlineData("/favicon.svg")]
    [InlineData("/apple-touch-icon.png")]
    [InlineData("/site.webmanifest")]
    [InlineData("/home/home.css")]
    [InlineData("/home/home.js")]
    [InlineData("/home/og.png")]
    public async Task Landing_assets_open_without_sign_in(string url)
    {
        Assert.Equal(HttpStatusCode.OK, (await Browser().GetAsync(url)).StatusCode);
    }

    /// <summary>The cloud as a server whose settings file names <paramref name="publicUrl"/> as its address.</summary>
    private HttpClient At(string publicUrl)
        => _cloud.WithWebHostBuilder(b => b.UseSetting("Cloud:PublicUrl", publicUrl))
            .CreateClient(new() { AllowAutoRedirect = false });

    [Theory]
    [InlineData("http://coduos.com/m/bakery?x=1", "https://coduos.com/m/bakery?x=1")]
    [InlineData("https://www.coduos.com/", "https://coduos.com/")]
    [InlineData("http://www.coduos.com/admin", "https://coduos.com/admin")]
    public async Task Plain_http_and_www_are_sent_to_the_one_public_address(string asked, string expected)
    {
        var response = await At("https://coduos.com").GetAsync(asked);

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_post_over_plain_http_is_redirected_as_a_post_and_the_public_address_itself_is_served()
    {
        var c = At("https://coduos.com");

        var post = await c.PostAsync("http://coduos.com/api/admin/v1/auth/login", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.PermanentRedirect, post.StatusCode);

        var home = await c.GetAsync("https://coduos.com/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.False(home.Headers.Contains("X-Robots-Tag"));
        Assert.Contains("Sitemap: https://coduos.com/sitemap.xml", await c.GetStringAsync("https://coduos.com/robots.txt"));
    }

    [Fact]
    public async Task The_test_site_keeps_itself_out_of_search_results()
    {
        var c = At("https://nexpos.tryasp.net");

        var home = await c.GetAsync("https://nexpos.tryasp.net/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Equal("noindex, nofollow", string.Join(",", home.Headers.GetValues("X-Robots-Tag")));
        var robots = await c.GetStringAsync("https://nexpos.tryasp.net/robots.txt");
        Assert.Contains("Disallow: /\n", robots);
        Assert.DoesNotContain("Sitemap:", robots);
    }
}
