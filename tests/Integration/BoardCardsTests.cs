using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class BoardCardsTests(DatabaseFixture db)
{
    [Fact]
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

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(windowName, html);
        Assert.Contains("class=\"office-group\"", html);
        Assert.Contains("aria-expanded=\"false\"", html);
        Assert.Contains("data-search=", html);
        Assert.Contains("data-states=", html);
        Assert.DoesNotContain("window-card", html);
        Assert.DoesNotContain("data-window-id", html);
        Assert.DoesNotContain("<html", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<nav", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);

        var url = $"/Board/Office/{officeId}";
        using var client = NewClient();
        using var office = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, office.StatusCode);
        var cards = await office.Content.ReadAsStringAsync();
        Assert.Contains("window-card", cards);
        Assert.Contains(windowName, cards);
        Assert.DoesNotContain(otherWindowName, cards);
        Assert.Contains("No official post yet", cards);
        Assert.Contains("No recent student reports", cards);
        Assert.DoesNotContain("<html", cards, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(office.Headers.ETag);
        Assert.True(office.Headers.CacheControl!.NoCache);
        foreach (var cold in new[] { false, true })
        {
            if (cold) await db.ResetBoardCacheAsync();
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.IfNoneMatch.Add(office.Headers.ETag!);
            using var unchanged = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
            Assert.Equal(office.Headers.ETag, unchanged.Headers.ETag);
            Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());
        }
    }

    [Fact]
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
        Assert.DoesNotContain("(02) 5335-1787 · Local 6287", ownCards);
        Assert.DoesNotContain("Contact number:", ownCards);
        Assert.DoesNotContain("9:00 AM", ownCards);

        var boardCards = WebUtility.HtmlDecode(await client.GetStringAsync("/Board/Cards"));
        var ownSection = OfficeSection(boardCards, ownName);
        Assert.Contains("data-hours=\"Wed–Sat, 9:00 AM–3:00 PM\"", ownSection);
        Assert.Contains("data-open-days=\"3 4 5 6\"", ownSection);
        Assert.DoesNotContain("class=\"office-hours\"", ownSection);
        Assert.Contains($"data-hours=\"{defaultHours}\"", OfficeSection(boardCards, defaultName));
    }

    private static string OfficeSection(string html, string officeName)
    {
        var officeAttribute = $"data-office=\"{officeName}\"";
        var officeAt = html.IndexOf(officeAttribute, StringComparison.Ordinal);
        Assert.True(officeAt >= 0, $"No office header for {officeName}");
        var sectionStart = html.LastIndexOf("<section class=\"office-group\"", officeAt, StringComparison.Ordinal);
        var sectionEnd = html.IndexOf("</section>", officeAt, StringComparison.Ordinal);
        Assert.True(sectionStart >= 0 && sectionEnd >= officeAt, $"No office section for {officeName}");
        return html[sectionStart..sectionEnd];
    }

    [Fact]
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
                Assert.True(bannerAt >= 0, $"No banner on {url}");
                Assert.True(bannerAt < html.IndexOf("class=\"office-group\"", StringComparison.Ordinal), $"Banner not above office headers on {url}");
                Assert.Contains(title, html);
                Assert.Contains("rel=\"noopener noreferrer\"", html);
            }
        }
        finally
        {
            await DeleteSuspensionAsync(id);
        }
    }

    [Fact]
    public async Task Banner_does_not_link_a_non_https_source()
    {
        await CreateWindowAsync();
        var id = await CreateSuspensionAsync($"Advisory {Guid.NewGuid():N}", "javascript:alert(1)");
        try
        {
            await db.ResetBoardCacheAsync();
            var html = await (await NewClient().GetAsync("/Board/Cards")).Content.ReadAsStringAsync();
            Assert.Contains("Official suspension", html);
            Assert.DoesNotContain("javascript:", html);
        }
        finally
        {
            await DeleteSuspensionAsync(id);
        }
    }

    [Fact]
    public async Task No_banner_when_no_suspension_is_active()
    {
        await CreateWindowAsync();

        var html = await (await NewClient().GetAsync("/")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("Official suspension", html);
    }

    [Fact]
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
        Assert.Equal(before, cached);
        Assert.DoesNotContain(distinctiveText, cached);

        using var response = await PostReportAsync(client, windowId, token, "Long");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var after = await client.GetStringAsync($"/Board/Office/{officeId}");
        Assert.NotEqual(before, after);
        Assert.Contains(distinctiveText, after);
        var cardStart = after.IndexOf($"data-window-id=\"{windowId}\"", StringComparison.Ordinal);
        Assert.True(cardStart >= 0, $"Missing data-window-id={windowId}");
        var cardEnd = after.IndexOf("</article>", cardStart, StringComparison.Ordinal);
        Assert.Contains("Long", after[cardStart..cardEnd]);
    }

    // GETs the details page: it issues the ic_did cookie and renders the antiforgery token.
    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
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
