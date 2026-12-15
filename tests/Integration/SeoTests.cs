using System.Net;
using System.Xml.Linq;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class SeoTests(DatabaseFixture db)
{
    private const string Origin = "https://iskocheck.onrender.com";
    private const string NoIndex = "<meta name=\"robots\" content=\"noindex\" />";

    [Fact]
    public async Task RobotsTxt_ListsDisallowsAndSitemap()
    {
        var response = await db.NewClient().GetAsync("/robots.txt");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Disallow: /Admin/", body);
        Assert.Contains($"Sitemap: {Origin}/sitemap.xml", body);
    }

    [Fact]
    public async Task SitemapXml_ListsActiveOfficesAndWindowsOnly()
    {
        var (officeId, windowId, _) = await CreateOfficeWithWindowAsync(isActive: true);
        var (inactiveOfficeId, _, _) = await CreateOfficeWithWindowAsync(isActive: false);

        var response = await db.NewClient().GetAsync("/sitemap.xml");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var locs = XDocument.Parse(body).Descendants(ns + "loc").Select(e => e.Value).ToList();
        Assert.Contains($"{Origin}/", locs);
        Assert.Contains($"{Origin}/Office/{officeId}", locs);
        Assert.Contains($"{Origin}/Window/{windowId}", locs);
        Assert.DoesNotContain($"{Origin}/Office/{inactiveOfficeId}", locs);
        Assert.Contains($"{Origin}/tl", locs);
        Assert.Contains($"{Origin}/tl/Privacy", locs);
        Assert.Contains($"{Origin}/tl/Office/{officeId}", locs);
        Assert.Contains($"{Origin}/tl/Window/{windowId}", locs);
        Assert.DoesNotContain($"{Origin}/tl/Office/{inactiveOfficeId}", locs);
    }

    [Fact]
    public async Task TagalogOfficePage_IsTagalogWithItsOwnCanonicalAndHreflang()
    {
        var (officeId, _, _) = await CreateOfficeWithWindowAsync(isActive: true);

        var response = await db.NewClient().GetAsync($"/tl/Office/{officeId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<html lang=\"fil\">", html);
        Assert.Contains($"<link rel=\"canonical\" href=\"{Origin}/tl/Office/{officeId}\" />", html);
        Assert.Contains($"<link rel=\"alternate\" hreflang=\"en\" href=\"{Origin}/Office/{officeId}\" />", html);
        Assert.Contains($"<link rel=\"alternate\" hreflang=\"tl\" href=\"{Origin}/tl/Office/{officeId}\" />", html);
        Assert.Contains($"<link rel=\"alternate\" hreflang=\"x-default\" href=\"{Origin}/Office/{officeId}\" />", html);
        Assert.Contains("sa PUP Sta. Mesa (Main): oras ng opisina", html);
        Assert.Contains($"\"item\":\"{Origin}/tl/Office/{officeId}\"", html);
        Assert.Contains($"\"item\":\"{Origin}/tl\"", html);
        Assert.DoesNotContain("name=\"robots\"", html);
    }

    [Fact]
    public async Task TagalogUrl_KeepsLaterUnprefixedPagesInTagalog()
    {
        var client = db.NewClient();

        var board = await client.GetStringAsync("/tl");
        var map = await client.GetStringAsync("/Map");

        Assert.Contains($"<link rel=\"canonical\" href=\"{Origin}/tl\" />", board);
        Assert.Contains("<html lang=\"fil\">", map);
        Assert.Contains($"<link rel=\"canonical\" href=\"{Origin}/Map\" />", map);
    }

    [Theory]
    [InlineData("/tl/Account/Login")]
    [InlineData("/tl/Office/abc")]
    [InlineData("/tl/Window/1/StudentReport")]
    [InlineData("/tl/tl")]
    public async Task TagalogPrefix_ServesOnlyIndexablePages(string path)
    {
        var response = await db.NewClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PrivacyPage_NamesTheTeamInDescriptionAndStructuredData()
    {
        var english = await db.NewClient().GetStringAsync("/Privacy");
        var tagalog = await db.NewClient().GetStringAsync("/tl/Privacy");

        Assert.Contains("Yancy Allen Tiburcio and Tyrone Louis Teemer.\" />", english);
        Assert.Contains("\"@type\":\"Person\",\"name\":\"Jimuelle Patron\"", english);
        Assert.Contains($"\"url\":\"{Origin}/Privacy\"", english);
        Assert.Contains("<title>Paunawa sa Privacy at team - IskoCheck</title>", tagalog);
        Assert.Contains("Yancy Allen Tiburcio at Tyrone Louis Teemer.\" />", tagalog);
        Assert.Contains($"\"url\":\"{Origin}/tl/Privacy\"", tagalog);
    }

    [Fact]
    public async Task LlmsTxt_ListsActiveOfficeLinks()
    {
        var (officeId, _, officeName) = await CreateOfficeWithWindowAsync(isActive: true);

        var body = await db.NewClient().GetStringAsync("/llms.txt");

        Assert.Contains("# IskoCheck", body);
        Assert.Contains($"[{officeName}]({Origin}/Office/{officeId})", body);
    }

    [Fact]
    public async Task LlmsTxt_KeepsAdminEnteredTextInsideItsListLine()
    {
        var suffix = Guid.NewGuid().ToString("N");
        int officeId;
        using (var scope = db.Factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var office = new Office
            {
                Name = $"SEO [x](https://evil.test) office {suffix}",
                Kind = OfficeKind.Other,
                Building = "Main\n## Injected",
                IsActive = true
            };
            context.Offices.Add(office);
            await context.SaveChangesAsync();
            officeId = office.Id;
        }

        var body = await db.NewClient().GetStringAsync("/llms.txt");

        Assert.Contains($"- [SEO \\[x\\](https://evil.test) office {suffix}]({Origin}/Office/{officeId}): Main ## Injected", body);
        Assert.DoesNotContain("\n## Injected", body);
    }

    [Fact]
    public async Task Board_HasCanonicalDescriptionOpenGraphAndStructuredData()
    {
        var html = await db.NewClient().GetStringAsync("/?q=test");

        Assert.Contains($"<link rel=\"canonical\" href=\"{Origin}/\" />", html);
        Assert.Contains("name=\"description\"", html);
        Assert.Contains("property=\"og:image\"", html);
        Assert.Contains("application/ld+json", html);
        Assert.Contains("\"@type\":\"WebSite\"", html);
        Assert.DoesNotContain("name=\"robots\"", html);
    }

    [Fact]
    public async Task OfficePage_RendersOfficeWindowsAndSeoTags()
    {
        var (officeId, windowId, officeName) = await CreateOfficeWithWindowAsync(isActive: true);
        var (inactiveOfficeId, _, _) = await CreateOfficeWithWindowAsync(isActive: false);
        var client = db.NewClient();

        var response = await client.GetAsync($"/Office/{officeId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($">{WebUtility.HtmlEncode(officeName)}</h1>", html);
        Assert.Contains($"href=\"/Window/{windowId}\"", html);
        Assert.Contains($"rel=\"canonical\" href=\"{Origin}/Office/{officeId}\"", html);
        Assert.Contains($"<link rel=\"alternate\" hreflang=\"tl\" href=\"{Origin}/tl/Office/{officeId}\" />", html);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("\"@type\":\"BreadcrumbList\"", html);
        Assert.Contains($"href=\"/Map?office={officeId}\"", html);

        var missing = await client.GetAsync($"/Office/{inactiveOfficeId}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Board_OfficeHeaderLinksToOfficePage()
    {
        var (officeId, _, _) = await CreateOfficeWithWindowAsync(isActive: true);

        var html = await db.NewClient().GetStringAsync("/");

        Assert.Contains($"href=\"/Office/{officeId}\"", html);
    }

    [Fact]
    public async Task WindowPage_HasCanonicalOfficeLinkAndBreadcrumbs()
    {
        var (officeId, windowId, _) = await CreateOfficeWithWindowAsync(isActive: true);

        var html = await db.NewClient().GetStringAsync($"/Window/{windowId}");

        Assert.Contains($"rel=\"canonical\" href=\"{Origin}/Window/{windowId}\"", html);
        Assert.Contains($"href=\"/Office/{officeId}\"", html);
        Assert.Contains("\"@type\":\"BreadcrumbList\"", html);
    }

    [Theory]
    [InlineData("/Account/Login")]
    [InlineData("/Window/2147483647")]
    public async Task PrivateAndErrorPages_AreNoIndexWithoutCanonical(string path)
    {
        var html = await (await db.NewClient().GetAsync(path)).Content.ReadAsStringAsync();

        Assert.Contains(NoIndex, html);
        Assert.DoesNotContain("rel=\"canonical\"", html);
    }

    [Theory]
    [InlineData("/Privacy", "<title>Privacy Notice and team - IskoCheck</title>")]
    [InlineData("/Map", "<title>PUP Sta. Mesa campus map - IskoCheck</title>")]
    [InlineData("/Window/2147483647", "<title>We can&#x2019;t find that page - IskoCheck</title>")]
    public async Task LocalizedTitles_RenderTheirText(string path, string expectedTitle)
    {
        var html = await (await db.NewClient().GetAsync(path)).Content.ReadAsStringAsync();

        Assert.Contains(expectedTitle, html);
    }

    [Fact]
    public async Task WindowPage_CrawlerVisit_IsNotLogged()
    {
        var (_, windowId, _) = await CreateOfficeWithWindowAsync(isActive: true);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/Window/{windowId}");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)");

        var response = await db.NewClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.UsageEvents.AnyAsync(e => e.ServiceWindowId == windowId));
    }

    private async Task<(int OfficeId, int WindowId, string OfficeName)> CreateOfficeWithWindowAsync(bool isActive)
    {
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office
        {
            Name = $"SEO test office {Guid.NewGuid():N}",
            Kind = OfficeKind.Registrar,
            Building = "Main",
            Latitude = 14.5979m,
            Longitude = 121.0085m,
            IsActive = isActive
        };
        var window = new ServiceWindow
        {
            Office = office,
            Name = $"SEO test window {Guid.NewGuid():N}",
            RoleLabel = "Registrar window rep",
            IsActive = true
        };
        context.ServiceWindows.Add(window);
        await context.SaveChangesAsync();
        return (office.Id, window.Id, office.Name);
    }
}
