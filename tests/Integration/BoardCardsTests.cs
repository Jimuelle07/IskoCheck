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
                Latitude = 14.5m,
                Longitude = 121.0m,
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
