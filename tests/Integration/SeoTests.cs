using System.Net;
using System.Xml.Linq;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class SeoTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string Origin = "https://iskocheck.onrender.com";
    private const string NoIndex = "<meta name=\"robots\" content=\"noindex\" />";

    [Test]
    public async Task RobotsTxt_ListsDisallowsAndSitemap()
    {
        var response = await db.NewClient().GetAsync("/robots.txt");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/plain"));
        Assert.That(body, Does.Contain("Disallow: /Admin/"));
        Assert.That(body, Does.Contain($"Sitemap: {Origin}/sitemap.xml"));
    }

    [Test]
    public async Task SitemapXml_ListsActiveOfficesAndWindowsOnly()
    {
        var (officeId, windowId, _) = await CreateOfficeWithWindowAsync(isActive: true);
        var (inactiveOfficeId, _, _) = await CreateOfficeWithWindowAsync(isActive: false);

        var response = await db.NewClient().GetAsync("/sitemap.xml");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/xml"));
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var locs = XDocument.Parse(body).Descendants(ns + "loc").Select(e => e.Value).ToList();
        Assert.That(locs, Does.Contain($"{Origin}/"));
        Assert.That(locs, Does.Contain($"{Origin}/Office/{officeId}"));
        Assert.That(locs, Does.Contain($"{Origin}/Window/{windowId}"));
        Assert.That(locs, Does.Not.Contain($"{Origin}/Office/{inactiveOfficeId}"));
        Assert.That(locs, Does.Contain($"{Origin}/tl"));
        Assert.That(locs, Does.Contain($"{Origin}/tl/Privacy"));
        Assert.That(locs, Does.Contain($"{Origin}/tl/Office/{officeId}"));
        Assert.That(locs, Does.Contain($"{Origin}/tl/Window/{windowId}"));
        Assert.That(locs, Does.Not.Contain($"{Origin}/tl/Office/{inactiveOfficeId}"));
    }

    [Test]
    public async Task TagalogOfficePage_IsTagalogWithItsOwnCanonicalAndHreflang()
    {
        var (officeId, _, _) = await CreateOfficeWithWindowAsync(isActive: true);

        var response = await db.NewClient().GetAsync($"/tl/Office/{officeId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(html, Does.Contain("<html lang=\"fil\">"));
        Assert.That(html, Does.Contain($"<link rel=\"canonical\" href=\"{Origin}/tl/Office/{officeId}\" />"));
        Assert.That(html, Does.Contain($"<link rel=\"alternate\" hreflang=\"en\" href=\"{Origin}/Office/{officeId}\" />"));
        Assert.That(html, Does.Contain($"<link rel=\"alternate\" hreflang=\"tl\" href=\"{Origin}/tl/Office/{officeId}\" />"));
        Assert.That(html, Does.Contain($"<link rel=\"alternate\" hreflang=\"x-default\" href=\"{Origin}/Office/{officeId}\" />"));
        Assert.That(html, Does.Contain("sa PUP Sta. Mesa (Main): oras ng opisina"));
        Assert.That(html, Does.Contain($"\"item\":\"{Origin}/tl/Office/{officeId}\""));
        Assert.That(html, Does.Contain($"\"item\":\"{Origin}/tl\""));
        Assert.That(html, Does.Not.Contain("name=\"robots\""));
    }

    [Test]
    public async Task TagalogUrl_KeepsLaterUnprefixedPagesInTagalog()
    {
        var client = db.NewClient();

        var board = await client.GetStringAsync("/tl");
        var map = await client.GetStringAsync("/Map");

        Assert.That(board, Does.Contain($"<link rel=\"canonical\" href=\"{Origin}/tl\" />"));
        Assert.That(map, Does.Contain("<html lang=\"fil\">"));
        Assert.That(map, Does.Contain($"<link rel=\"canonical\" href=\"{Origin}/Map\" />"));
    }

    [TestCase("/tl/Account/Login")]
    [TestCase("/tl/Office/abc")]
    [TestCase("/tl/Window/1/StudentReport")]
    [TestCase("/tl/tl")]
    public async Task TagalogPrefix_ServesOnlyIndexablePages(string path)
    {
        var response = await db.NewClient().GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task PrivacyPage_NamesTheTeamInDescriptionAndStructuredData()
    {
        var english = await db.NewClient().GetStringAsync("/Privacy");
        var tagalog = await db.NewClient().GetStringAsync("/tl/Privacy");

        Assert.That(english, Does.Contain("Yancy Allen Tiburcio and Tyrone Louis Teemer.\" />"));
        Assert.That(english, Does.Contain("\"@type\":\"Person\",\"name\":\"Jimuelle Patron\""));
        Assert.That(english, Does.Contain($"\"url\":\"{Origin}/Privacy\""));
        Assert.That(tagalog, Does.Contain("<title>Paunawa sa Privacy at team - IskoCheck</title>"));
        Assert.That(tagalog, Does.Contain("Yancy Allen Tiburcio at Tyrone Louis Teemer.\" />"));
        Assert.That(tagalog, Does.Contain($"\"url\":\"{Origin}/tl/Privacy\""));
    }

    [Test]
    public async Task LlmsTxt_ListsActiveOfficeLinks()
    {
        var (officeId, _, officeName) = await CreateOfficeWithWindowAsync(isActive: true);

        var body = await db.NewClient().GetStringAsync("/llms.txt");

        Assert.That(body, Does.Contain("# IskoCheck"));
        Assert.That(body, Does.Contain($"[{officeName}]({Origin}/Office/{officeId})"));
    }

    [Test]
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

        Assert.That(body, Does.Contain($"- [SEO \\[x\\](https://evil.test) office {suffix}]({Origin}/Office/{officeId}): Main ## Injected"));
        Assert.That(body, Does.Not.Contain("\n## Injected"));
    }

    [Test]
    public async Task Board_HasCanonicalDescriptionOpenGraphAndStructuredData()
    {
        var html = await db.NewClient().GetStringAsync("/?q=test");

        Assert.That(html, Does.Contain($"<link rel=\"canonical\" href=\"{Origin}/\" />"));
        Assert.That(html, Does.Contain("name=\"description\""));
        Assert.That(html, Does.Contain("property=\"og:image\""));
        Assert.That(html, Does.Contain("application/ld+json"));
        Assert.That(html, Does.Contain("\"@type\":\"WebSite\""));
        Assert.That(html, Does.Not.Contain("name=\"robots\""));
    }

    [Test]
    public async Task OfficePage_RendersOfficeWindowsAndSeoTags()
    {
        var (officeId, windowId, officeName) = await CreateOfficeWithWindowAsync(isActive: true);
        var (inactiveOfficeId, _, _) = await CreateOfficeWithWindowAsync(isActive: false);
        var client = db.NewClient();

        var response = await client.GetAsync($"/Office/{officeId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(html, Does.Contain($">{WebUtility.HtmlEncode(officeName)}</h1>"));
        Assert.That(html, Does.Contain($"href=\"/Window/{windowId}\""));
        Assert.That(html, Does.Contain($"rel=\"canonical\" href=\"{Origin}/Office/{officeId}\""));
        Assert.That(html, Does.Contain($"<link rel=\"alternate\" hreflang=\"tl\" href=\"{Origin}/tl/Office/{officeId}\" />"));
        Assert.That(html, Does.Contain("<html lang=\"en\">"));
        Assert.That(html, Does.Contain("\"@type\":\"BreadcrumbList\""));
        Assert.That(html, Does.Contain($"href=\"/Map?office={officeId}\""));

        var missing = await client.GetAsync($"/Office/{inactiveOfficeId}");
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Board_OfficeHeaderLinksToOfficePage()
    {
        var (officeId, _, _) = await CreateOfficeWithWindowAsync(isActive: true);

        var html = await db.NewClient().GetStringAsync("/");

        Assert.That(html, Does.Contain($"href=\"/Office/{officeId}\""));
    }

    [Test]
    public async Task WindowPage_HasCanonicalOfficeLinkAndBreadcrumbs()
    {
        var (officeId, windowId, _) = await CreateOfficeWithWindowAsync(isActive: true);

        var html = await db.NewClient().GetStringAsync($"/Window/{windowId}");

        Assert.That(html, Does.Contain($"rel=\"canonical\" href=\"{Origin}/Window/{windowId}\""));
        Assert.That(html, Does.Contain($"href=\"/Office/{officeId}\""));
        Assert.That(html, Does.Contain("\"@type\":\"BreadcrumbList\""));
    }

    [TestCase("/Account/Login")]
    [TestCase("/Window/2147483647")]
    public async Task PrivateAndErrorPages_AreNoIndexWithoutCanonical(string path)
    {
        var html = await (await db.NewClient().GetAsync(path)).Content.ReadAsStringAsync();

        Assert.That(html, Does.Contain(NoIndex));
        Assert.That(html, Does.Not.Contain("rel=\"canonical\""));
    }

    [TestCase("/Privacy", "<title>Privacy Notice and team - IskoCheck</title>")]
    [TestCase("/Map", "<title>PUP Sta. Mesa campus map - IskoCheck</title>")]
    [TestCase("/Window/2147483647", "<title>We can&#x2019;t find that page - IskoCheck</title>")]
    public async Task LocalizedTitles_RenderTheirText(string path, string expectedTitle)
    {
        var html = await (await db.NewClient().GetAsync(path)).Content.ReadAsStringAsync();

        Assert.That(html, Does.Contain(expectedTitle));
    }

    [Test]
    public async Task WindowPage_CrawlerVisit_IsNotLogged()
    {
        var (_, windowId, _) = await CreateOfficeWithWindowAsync(isActive: true);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/Window/{windowId}");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)");

        var response = await db.NewClient().SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await context.UsageEvents.AnyAsync(e => e.ServiceWindowId == windowId), Is.False);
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
