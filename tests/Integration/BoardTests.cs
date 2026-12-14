using System.Net;
using System.Text.RegularExpressions;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public partial class BoardTests(DatabaseFixture db)
{
    private const string RoleLabel = "Registrar window rep";

    [Fact]
    public async Task Board_Anonymous_ShowsAllActiveWindows()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var active = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            var office = NewOffice($"Active office {i} {suffix}", isActive: true);
            active.Add(await AddWindowAsync(office, $"Active window {i} {suffix}", isActive: true));
        }
        var inactiveWindow = await AddWindowAsync(
            NewOffice($"Office with inactive window {suffix}", isActive: true), $"Inactive window {suffix}", isActive: false);
        var inactiveOffice = NewOffice($"Inactive office {suffix}", isActive: false);
        var windowInInactiveOffice = await AddWindowAsync(inactiveOffice, $"Window in inactive office {suffix}", isActive: true);

        var (status, html, location) = await GetBoardAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(location);
        foreach (var name in active)
        {
            Assert.Contains(name, html);
        }
        Assert.DoesNotContain(inactiveWindow, html);
        Assert.DoesNotContain(windowInInactiveOffice, html);
        Assert.DoesNotContain(inactiveOffice.Name, html);
    }

    [Fact]
    public async Task Board_EveryEntryHasSourceAndAge()
    {
        var now = Now();
        var today = db.Factory.Services.GetRequiredService<ClockService>().Today();
        var suffix = Guid.NewGuid().ToString("N");
        var office = NewOffice($"Board office {suffix}", isActive: true);

        var fresh = await AddWindowIdAsync(office, $"Fresh {suffix}");
        var stale = await AddWindowIdAsync(office, $"Stale {suffix}");
        var noPost = await AddWindowIdAsync(office, $"No post {suffix}");
        var student = await AddWindowIdAsync(office, $"Student {suffix}");

        await AddPostAsync(fresh, WindowState.Open, now.AddMinutes(-10), today);
        // 5 h is past the default 240-minute threshold but still inside the fake clock's Manila day.
        await AddPostAsync(stale, WindowState.Closed, now.AddHours(-5), today);
        await AddReportAsync(student, now.AddMinutes(-5), today);

        var (status, html, _) = await GetBoardAsync(office.Id);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertEveryCardHasSourceAndAge(html);

        var freshCard = CardHtml(html, fresh);
        Assert.Contains("Open", freshCard);
        Assert.Contains($"Official office · {RoleLabel} · 10 min ago", freshCard);

        var staleCard = CardHtml(html, stale);
        Assert.Contains("Unconfirmed today", staleCard);
        Assert.Contains("Last official post 5 h 0 min ago", staleCard);
        Assert.DoesNotContain("Closed", staleCard);

        var noPostCard = CardHtml(html, noPost);
        Assert.Contains("Unconfirmed today", noPostCard);
        Assert.Contains("No official post yet", noPostCard);

        var studentCard = CardHtml(html, student);
        Assert.Contains("Student-reported", studentCard);
        Assert.Contains(">Short</dd>", studentCard);
        Assert.Contains("Student-reported · 5 min ago · 1 report today", studentCard);
        Assert.Contains("data-level=\"0\"", studentCard);
        Assert.Single(Regex.Matches(studentCard, "<span class=\"on\">"));
        Assert.DoesNotContain("View details", studentCard);

        var title = $"Classes suspended {suffix}";
        var suspensionId = await AddSuspensionAsync(title, now);
        try
        {
            (status, html, _) = await GetBoardAsync(office.Id);
            Assert.Equal(HttpStatusCode.OK, status);
            AssertEveryCardHasSourceAndAge(html);

            var (_, headers, _) = await GetBoardAsync();
            var bannerAt = headers.IndexOf("Official suspension · PUP", StringComparison.Ordinal);
            var officesAt = headers.IndexOf("class=\"office-group\"", StringComparison.Ordinal);
            Assert.True(bannerAt >= 0, "No suspension banner");
            Assert.True(bannerAt < officesAt, "Banner is not before the office headers");
            var banner = headers[bannerAt..officesAt];
            Assert.Contains(title, banner);
            Assert.Contains("5 min ago", banner);

            foreach (var id in new[] { fresh, stale, noPost, student })
            {
                Assert.Contains("Official suspension · 5 min ago", CardHtml(html, id));
            }
        }
        finally
        {
            // An active suspension overrides every card, so it must not outlive this test.
            await DeleteSuspensionAsync(suspensionId);
        }
    }

    // FR-005: recent reports have their own source and age; empty queues use a compact line.
    private static void AssertEveryCardHasSourceAndAge(string html)
    {
        var cards = CardRegex().Matches(html);
        Assert.NotEmpty(cards);
        foreach (Match card in cards)
        {
            var text = card.Value;
            var official = OfficialLineRegex().IsMatch(text)
                || text.Contains("No official post yet", StringComparison.Ordinal);
            Assert.True(official, $"Card without an official source and age: {text}");

            var studentBlock = text.Contains("No recent student reports", StringComparison.Ordinal)
                || StudentLineRegex().IsMatch(text);
            Assert.True(studentBlock, $"Card without a student block: {text}");
        }
    }

    private async Task<(HttpStatusCode status, string html, Uri? location)> GetBoardAsync(int? officeId = null)
    {
        using var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (officeId.HasValue) await db.ResetBoardCacheAsync();
        var response = await client.GetAsync(officeId.HasValue ? $"/Board/Office/{officeId}" : "/");
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location);
    }

    private DateTime Now() =>
        db.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

    private static Office NewOffice(string name, bool isActive) => new()
    {
        Name = name,
        Kind = OfficeKind.Registrar,
        Building = "Main",
        Latitude = 14.5979m,
        Longitude = 121.0085m,
        IsActive = isActive
    };

    private async Task<string> AddWindowAsync(Office office, string name, bool isActive) =>
        (await SaveWindowAsync(office, name, isActive)).Name;

    private async Task<int> AddWindowIdAsync(Office office, string name) =>
        (await SaveWindowAsync(office, name, isActive: true)).Id;

    // Attaches an office saved by an earlier call so its windows share one office row.
    private async Task<ServiceWindow> SaveWindowAsync(Office office, string name, bool isActive)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (office.Id != 0)
        {
            ctx.Attach(office);
        }
        var window = new ServiceWindow { Office = office, Name = name, RoleLabel = RoleLabel, IsActive = isActive };
        ctx.ServiceWindows.Add(window);
        await ctx.SaveChangesAsync();
        return window;
    }

    private async Task AddPostAsync(int windowId, WindowState state, DateTime postedAtUtc, DateOnly serviceDate)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repId = await ctx.Users.Select(u => u.Id).FirstOrDefaultAsync() ?? await CreateRepIdAsync(scope);
        ctx.OfficeStatuses.Add(new OfficeStatus
        {
            ServiceWindowId = windowId,
            State = state,
            PostedAtUtc = postedAtUtc,
            ServiceDate = serviceDate,
            PostedByUserId = repId,
            RoleLabelSnapshot = RoleLabel
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task<string> CreateRepIdAsync(IServiceScope scope)
    {
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
        var email = $"board-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        Assert.True((await users.CreateAsync(user, "Test-Pass1!")).Succeeded);
        return user.Id;
    }

    private async Task AddReportAsync(int windowId, DateTime createdAtUtc, DateOnly serviceDate)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.QueueReports.Add(new QueueReport
        {
            ServiceWindowId = windowId,
            Level = QueueLevel.Short,
            CreatedAtUtc = createdAtUtc,
            ServiceDate = serviceDate,
            DeviceHash = new string('a', 64)
        });
        await ctx.SaveChangesAsync();
    }

    private async Task<int> AddSuspensionAsync(string title, DateTime now)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suspension = new Suspension
        {
            SourceKind = SuspensionSource.Pup,
            SourceUrl = "https://example.test/advisory",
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

    private async Task DeleteSuspensionAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Suspensions.Where(s => s.Id == id).ExecuteDeleteAsync();
    }

    private static string CardHtml(string html, int windowId)
    {
        var start = html.IndexOf($"data-window-id=\"{windowId}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No board card for window {windowId}");
        var end = html.IndexOf("</article>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    private const string Age = @"(just now|\d+ min ago|\d+ h \d+ min ago|yesterday|\d+ days ago)";

    [GeneratedRegex("data-window-id=.*?</article>", RegexOptions.Singleline)]
    private static partial Regex CardRegex();

    [GeneratedRegex(@"(Official office · [^<]+ · |Official suspension · |Last official post )" + Age)]
    private static partial Regex OfficialLineRegex();

    [GeneratedRegex(@"Student-reported · " + Age + " · ")]
    private static partial Regex StudentLineRegex();
}
