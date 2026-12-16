using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class BoardCardsTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Cards_returns_headers_only_and_office_cards_revalidate_without_layout()
    {
        var windowName = await CreateWindowAsync();
        var otherWindowName = await CreateWindowAsync();
        int officeId;
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            officeId = await ctx.ServiceWindows.Where(w => w.Name == windowName).Select(w => w.OfficeId).SingleAsync();
        }

        await db.ResetBoardCacheAsync();
        var response = await NewClient().GetAsync("/Board/Cards");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain(windowName));
        Assert.That(html, Does.Contain("class=\"office-group\""));
        Assert.That(html, Does.Contain("aria-expanded=\"false\""));
        Assert.That(html, Does.Contain("data-search="));
        Assert.That(html, Does.Contain("data-states="));
        Assert.That(html, Does.Not.Contain("window-card"));
        Assert.That(html, Does.Not.Contain("data-window-id"));
        Assert.That(html, Does.Not.Contain("<html").IgnoreCase);
        Assert.That(html, Does.Not.Contain("<nav").IgnoreCase);
        Assert.That(html, Does.Not.Contain("<script").IgnoreCase);

        var url = $"/Board/Office/{officeId}";
        using var client = NewClient();
        using var office = await client.GetAsync(url);
        Assert.That(office.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var cards = await office.Content.ReadAsStringAsync();
        Assert.That(cards, Does.Contain("window-card"));
        Assert.That(cards, Does.Contain(windowName));
        Assert.That(cards, Does.Not.Contain(otherWindowName));
        Assert.That(cards, Does.Contain("No official post yet"));
        Assert.That(cards, Does.Contain("No recent student reports"));
        Assert.That(cards, Does.Not.Contain("<html").IgnoreCase);
        Assert.That(office.Headers.ETag, Is.Not.Null);
        Assert.That(office.Headers.CacheControl!.NoCache, Is.True);
        foreach (var cold in new[] { false, true })
        {
            if (cold) await db.ResetBoardCacheAsync();
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.IfNoneMatch.Add(office.Headers.ETag!);
            using var unchanged = await client.SendAsync(request);
            Assert.That(unchanged.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
            Assert.That(unchanged.Headers.ETag, Is.EqualTo(office.Headers.ETag));
            Assert.That(await unchanged.Content.ReadAsByteArrayAsync(), Is.Empty);
        }
    }

    [Test]
    public async Task Offices_carry_custom_or_default_hours_for_the_notification_and_window_cards_hide_hours_and_contact_numbers()
    {
        int ownId, defaultId;
        string ownName, defaultName, defaultHours;
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var suffix = Guid.NewGuid().ToString("N");
            Office NewOffice(string name, string? hours, string? contact) => new()
            {
                Name = $"{name} {suffix}", Kind = OfficeKind.Other, IsActive = true, Hours = hours, ContactNumber = contact,
                Windows = { new ServiceWindow { Name = $"Window {name} {suffix}", RoleLabel = "Window rep", IsActive = true } }
            };
            var own = NewOffice("Own hours", "Wed–Sat, 9:00 AM–3:00 PM", "(02) 5335-1787 · Local 6287");
            var fallback = NewOffice("Default hours", null, null);
            ctx.Offices.AddRange(own, fallback);
            await ctx.SaveChangesAsync();
            (ownId, defaultId) = (own.Id, fallback.Id);
            (ownName, defaultName) = (own.Name, fallback.Name);
            defaultHours = (await ctx.SystemSettings.AsNoTracking().SingleOrDefaultAsync())?.DefaultOfficeHours
                ?? new SystemSettings { ServiceHoursStart = new TimeOnly(8, 0), ServiceHoursEnd = new TimeOnly(17, 0) }.DefaultOfficeHours;
        }
        await db.ResetBoardCacheAsync();
        using var client = NewClient();

        var ownCards = WebUtility.HtmlDecode(await client.GetStringAsync($"/Board/Office/{ownId}"));
        Assert.That(ownCards, Does.Not.Contain("(02) 5335-1787 · Local 6287"));
        Assert.That(ownCards, Does.Not.Contain("Contact number:"));
        Assert.That(ownCards, Does.Not.Contain("9:00 AM"));

        var boardCards = WebUtility.HtmlDecode(await client.GetStringAsync("/Board/Cards"));
        var ownSection = OfficeSection(boardCards, ownName);
        Assert.That(ownSection, Does.Contain("data-hours=\"Wed–Sat, 9:00 AM–3:00 PM\""));
        Assert.That(ownSection, Does.Contain("data-open-days=\"3 4 5 6\""));
        Assert.That(ownSection, Does.Not.Contain("class=\"office-hours\""));
        Assert.That(OfficeSection(boardCards, defaultName), Does.Contain($"data-hours=\"{defaultHours}\""));
    }

    private static string OfficeSection(string html, string officeName)
    {
        var officeAttribute = $"data-office=\"{officeName}\"";
        var officeAt = html.IndexOf(officeAttribute, StringComparison.Ordinal);
        Assert.That(officeAt >= 0, Is.True, $"No office header for {officeName}");
        var sectionStart = html.LastIndexOf("<section class=\"office-group\"", officeAt, StringComparison.Ordinal);
        var sectionEnd = html.IndexOf("</section>", officeAt, StringComparison.Ordinal);
        Assert.That(sectionStart >= 0 && sectionEnd >= officeAt, Is.True, $"No office section for {officeName}");
        return html[sectionStart..sectionEnd];
    }

    [Test]
    public async Task Active_suspension_banner_renders_above_the_cards_on_both_routes()
    {
        await CreateWindowAsync();
        var title = $"Classes suspended {Guid.NewGuid():N}";
        var id = await CreateSuspensionAsync(title, "https://example.test/advisory");
        try
        {
            foreach (var url in new[] { "/", "/Board/Cards" })
            {
                await db.ResetBoardCacheAsync();
                var html = await (await NewClient().GetAsync(url)).Content.ReadAsStringAsync();
                var bannerAt = html.IndexOf("Official suspension · PUP", StringComparison.Ordinal);
                Assert.That(bannerAt >= 0, Is.True, $"No banner on {url}");
                Assert.That(bannerAt < html.IndexOf("class=\"office-group\"", StringComparison.Ordinal), Is.True, $"Banner not above office headers on {url}");
                Assert.That(html, Does.Contain(title));
                Assert.That(html, Does.Contain("rel=\"noopener noreferrer\""));
            }
        }
        finally
        {
            await DeleteSuspensionAsync(id);
        }
    }

    [Test]
    public async Task Banner_does_not_link_a_non_https_source()
    {
        await CreateWindowAsync();
        var id = await CreateSuspensionAsync($"Advisory {Guid.NewGuid():N}", "javascript:alert(1)");
        try
        {
            await db.ResetBoardCacheAsync();
            var html = await (await NewClient().GetAsync("/Board/Cards")).Content.ReadAsStringAsync();
            Assert.That(html, Does.Contain("Official suspension"));
            Assert.That(html, Does.Not.Contain("javascript:"));
        }
        finally
        {
            await DeleteSuspensionAsync(id);
        }
    }

    [Test]
    public async Task No_banner_when_no_suspension_is_active()
    {
        await CreateWindowAsync();

        var html = await (await NewClient().GetAsync("/")).Content.ReadAsStringAsync();

        Assert.That(html, Does.Not.Contain("Official suspension"));
    }

    [Test]
    public async Task Board_cards_are_served_from_cache_until_a_report_evicts_them()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var windowName = await CreateWindowAsync();
        int windowId;
        int officeId;
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            windowId = await ctx.ServiceWindows.Where(w => w.Name == windowName).Select(w => w.Id).SingleAsync();
            officeId = await ctx.ServiceWindows.Where(w => w.Id == windowId).Select(w => w.OfficeId).SingleAsync();
        }
        using var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);
        await db.ResetBoardCacheAsync();
        var before = await client.GetStringAsync($"/Board/Office/{officeId}");
        const string distinctiveText = "Direct database cache sentinel";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var window = await ctx.ServiceWindows.SingleAsync(w => w.Id == windowId);
            window.Name = $"{windowName} {distinctiveText}";
            await ctx.SaveChangesAsync();
        }

        var cached = await client.GetStringAsync($"/Board/Office/{officeId}");
        Assert.That(cached, Is.EqualTo(before));
        Assert.That(cached, Does.Not.Contain(distinctiveText));

        using var response = await PostReportAsync(client, windowId, token, "Long");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var after = await client.GetStringAsync($"/Board/Office/{officeId}");
        Assert.That(after, Is.Not.EqualTo(before));
        Assert.That(after, Does.Contain(distinctiveText));
        var cardStart = after.IndexOf($"data-window-id=\"{windowId}\"", StringComparison.Ordinal);
        Assert.That(cardStart >= 0, Is.True, $"Missing data-window-id={windowId}");
        var cardEnd = after.IndexOf("</article>", cardStart, StringComparison.Ordinal);
        Assert.That(after[cardStart..cardEnd], Does.Contain("Long"));
    }

    // GETs the details page: it issues the ic_did cookie and renders the antiforgery token.
    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        return (AntiforgeryHelper.ExtractToken(html, $"/Window/{windowId}"), DeviceCookie.From(response));
    }

    private static Task<HttpResponseMessage> PostReportAsync(HttpClient client, int windowId, string token, string level) =>
        client.PostAsync($"/Window/{windowId}/QueueReport", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["QueueLevel"] = level,
            [AntiforgeryHelper.FieldName] = token,
            ["cf-turnstile-response"] = "test-token"
        }));

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> CreateWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var window = new ServiceWindow
        {
            Office = new Office
            {
                Name = $"Office {suffix}",
                Kind = OfficeKind.Other,
                Building = "Main",
                Latitude = 14.5979m,
                Longitude = 121.0085m,
                IsActive = true
            },
            Name = $"Window {suffix}",
            RoleLabel = "Window rep",
            IsActive = true
        };
        ctx.ServiceWindows.Add(window);
        await ctx.SaveChangesAsync();
        return window.Name;
    }

    private async Task<int> CreateSuspensionAsync(string title, string sourceUrl)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var suspension = new Suspension
        {
            SourceKind = SuspensionSource.Pup,
            SourceUrl = sourceUrl,
            Title = title,
            Type = SuspensionType.Classes,
            StartsAtUtc = now.AddHours(-1),
            EndsAtUtc = now.AddHours(1),
            PublishedAtUtc = now.AddMinutes(-5),
            IngestedAtUtc = now,
            ExternalId = Guid.NewGuid().ToString("N")
        };
        ctx.Suspensions.Add(suspension);
        await ctx.SaveChangesAsync();
        return suspension.Id;
    }

    // Suspensions override every card, so remove it before other tests read the shared board.
    private async Task DeleteSuspensionAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Suspensions.Where(s => s.Id == id).ExecuteDeleteAsync();
    }
}
