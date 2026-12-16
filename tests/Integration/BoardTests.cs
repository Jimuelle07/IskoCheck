using System.Net;
using System.Text.RegularExpressions;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public partial class BoardTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string RoleLabel = "Registrar window rep";

    [Test]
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

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(location, Is.Null);
        foreach (var name in active)
        {
            Assert.That(html, Does.Contain(name));
        }
        Assert.That(html, Does.Not.Contain(inactiveWindow));
        Assert.That(html, Does.Not.Contain(windowInInactiveOffice));
        Assert.That(html, Does.Not.Contain(inactiveOffice.Name));
    }

    [Test]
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
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        AssertEveryCardHasSourceAndAge(html);

        var freshCard = CardHtml(html, fresh);
        Assert.That(freshCard, Does.Contain("Open"));
        Assert.That(freshCard, Does.Contain($"Official office · {RoleLabel} · 10 min ago"));

        var staleCard = CardHtml(html, stale);
        Assert.That(staleCard, Does.Contain("Unconfirmed today"));
        Assert.That(staleCard, Does.Contain("Last official post 5 h 0 min ago"));
        Assert.That(staleCard, Does.Not.Contain("Closed"));

        var noPostCard = CardHtml(html, noPost);
        Assert.That(noPostCard, Does.Contain("Unconfirmed today"));
        Assert.That(noPostCard, Does.Contain("No official post yet"));

        var studentCard = CardHtml(html, student);
        Assert.That(studentCard, Does.Contain("Student-reported"));
        Assert.That(studentCard, Does.Contain(">Short</dd>"));
        Assert.That(studentCard, Does.Contain("Student-reported · 5 min ago · 1 report today"));
        Assert.That(studentCard, Does.Contain("data-level=\"0\""));
        Assert.That(Regex.Matches(studentCard, "<span class=\"on\">"), Has.Exactly(1).Items);
        Assert.That(studentCard, Does.Not.Contain("View details"));

        var title = $"Classes suspended {suffix}";
        var suspensionId = await AddSuspensionAsync(title, now);
        try
        {
            (status, html, _) = await GetBoardAsync(office.Id);
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            AssertEveryCardHasSourceAndAge(html);

            var (_, headers, _) = await GetBoardAsync();
            var bannerAt = headers.IndexOf("Official suspension · PUP", StringComparison.Ordinal);
            var officesAt = headers.IndexOf("class=\"office-group\"", StringComparison.Ordinal);
            Assert.That(bannerAt >= 0, Is.True, "No suspension banner");
            Assert.That(bannerAt < officesAt, Is.True, "Banner is not before the office headers");
            var banner = headers[bannerAt..officesAt];
            Assert.That(banner, Does.Contain(title));
            Assert.That(banner, Does.Contain("5 min ago"));

            foreach (var id in new[] { fresh, stale, noPost, student })
            {
                Assert.That(CardHtml(html, id), Does.Contain("Official suspension · 5 min ago"));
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
        Assert.That(cards, Is.Not.Empty);
        foreach (Match card in cards)
        {
            var text = card.Value;
            var official = OfficialLineRegex().IsMatch(text)
                || text.Contains("No official post yet", StringComparison.Ordinal);
            Assert.That(official, Is.True, $"Card without an official source and age: {text}");

            var studentBlock = text.Contains("No recent student reports", StringComparison.Ordinal)
                || StudentLineRegex().IsMatch(text);
            Assert.That(studentBlock, Is.True, $"Card without a student block: {text}");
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
        Assert.That((await users.CreateAsync(user, "Test-Pass1!")).Succeeded, Is.True);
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
        Assert.That(start >= 0, Is.True, $"No board card for window {windowId}");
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
