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
    public async Task Cards_returns_the_fragment_without_layout()
    {
        var windowName = await CreateWindowAsync();

        await db.ResetBoardCacheAsync();
        var response = await NewClient().GetAsync("/Board/Cards");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(windowName, html);
        Assert.Contains("No official post yet", html);
        Assert.Contains("No recent student reports", html);
        Assert.DoesNotContain("<html", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<nav", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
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
                var bannerAt = html.IndexOf("Official suspension · Pup", StringComparison.Ordinal);
                Assert.True(bannerAt >= 0, $"No banner on {url}");
                Assert.True(bannerAt < html.IndexOf("data-window-id", StringComparison.Ordinal), $"Banner not above cards on {url}");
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
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            windowId = await ctx.ServiceWindows.Where(w => w.Name == windowName).Select(w => w.Id).SingleAsync();
        }
        using var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);
        await db.ResetBoardCacheAsync();
        var before = await client.GetStringAsync("/Board/Cards");
        const string distinctiveText = "Direct database cache sentinel";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var window = await ctx.ServiceWindows.SingleAsync(w => w.Id == windowId);
            window.Name = $"{windowName} {distinctiveText}";
            await ctx.SaveChangesAsync();
        }

        var cached = await client.GetStringAsync("/Board/Cards");
        Assert.Equal(before, cached);
        Assert.DoesNotContain(distinctiveText, cached);

        using var response = await PostReportAsync(client, windowId, token, "Long");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var after = await client.GetStringAsync("/Board/Cards");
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
            [AntiforgeryHelper.FieldName] = token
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
