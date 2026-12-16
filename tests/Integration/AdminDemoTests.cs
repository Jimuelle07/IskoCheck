using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public class AdminDemoTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Randomize_posts_one_fresh_demo_status_per_eligible_window()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(10, 0));
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        var (_, first, second, inactive) = await CreateOfficeAsync();
        var (_, closedWindow, _, _) = await CreateOfficeAsync(officeActive: false);

        var response = await PostAsync(client, "Randomize");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Is.EqualTo("/Admin/Demo"));

        using var scope = app.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
        var nowUtc = db.Clock.GetUtcNow().UtcDateTime;
        var threshold = await ctx.SystemSettings.Where(s => s.Id == 1)
            .Select(s => (int?)s.StalenessThresholdMinutes).SingleOrDefaultAsync() ?? 240;

        var eligible = await ctx.ServiceWindows.Where(w => w.IsActive && w.Office!.IsActive).Select(w => w.Id).ToListAsync();
        Assert.That(eligible, Does.Contain(first.Id));
        Assert.That(eligible, Does.Contain(second.Id));
        var demo = await ctx.OfficeStatuses.Where(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel).ToListAsync();
        foreach (var group in demo.GroupBy(s => s.ServiceWindowId))
            Assert.That(group, Has.Exactly(1).Items);
        Assert.That(demo.Any(s => s.ServiceWindowId == inactive.Id || s.ServiceWindowId == closedWindow.Id), Is.False);
        foreach (var s in demo)
        {
            Assert.That(s.ServiceDate, Is.InRange(today.AddDays(-1), today));
            if (s.ServiceDate == today) Assert.That(s.PostedAtUtc, Is.InRange(nowUtc.AddMinutes(-threshold), nowUtc));
            else Assert.That(s.ServiceDate, Is.EqualTo(today.AddDays(-1)));
            Assert.That(s.Note is null || s.Note.Length <= 140, Is.True);
        }

        var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
        var unconfirmed = snapshot.Windows.Where(w => w.Status.State == DisplayState.Unconfirmed).Select(w => w.Window.Id).ToHashSet();
        var reports = await ctx.QueueReports.Where(r => r.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)).ToListAsync();
        foreach (var r in reports)
        {
            Assert.That(r.DeviceHash.Length, Is.EqualTo(64));
            Assert.That(r.ServiceDate, Is.EqualTo(today));
            Assert.That(unconfirmed, Does.Not.Contain(r.ServiceWindowId));
        }

        var demoConfirmations = await ctx.Confirmations
            .Where(c => c.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)).ToListAsync();
        foreach (var c in demoConfirmations)
        {
            Assert.That(c.DeviceHash.Length, Is.EqualTo(64));
            Assert.That(eligible, Does.Contain(c.ServiceWindowId));
            Assert.That(c.ServiceDate, Is.InRange(today.AddDays(-30), today.AddDays(-1)));
        }
        // Demo seeds past days' confirmations as sample "Did the previous report match?" answers.
        Assert.That(demoConfirmations.Count(c => c.ServiceWindowId == first.Id || c.ServiceWindowId == second.Id), Is.InRange(6, 24));

        var page = await client.GetStringAsync("/Admin/Demo");
        Assert.That(page, Does.Contain("Demo data created:"));
        Assert.That(page, Does.Not.Contain("An official suspension is active"));
        snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
        foreach (var window in snapshot.Windows.Where(w => eligible.Contains(w.Window.Id)))
        {
            var status = demo.SingleOrDefault(s => s.ServiceWindowId == window.Window.Id);
            Assert.That(window.Status.State, Is.EqualTo(status is null || status.ServiceDate < today ? DisplayState.Unconfirmed : status.State switch
            {
                WindowState.Open => DisplayState.Open,
                WindowState.Limited => DisplayState.Limited,
                _ => DisplayState.Closed
            }));
        }

        // Other tests in the collection read the shared board; leave no demo rows behind.
        Assert.That((await PostAsync(client, "Clear")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
    }

    [Test]
    public async Task Randomize_replaces_old_demo_rows_and_clear_keeps_real_rows()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(10, 0));
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        var (_, window, _, _) = await CreateOfficeAsync();
        var real = await AddRealRowsAsync(app, window.Id);

        // Unconfirmed windows are picked at random and only half keep a post, so the total varies per run;
        // replacement means no window ever accumulates more than one demo status.
        for (var run = 0; run < 2; run++)
        {
            Assert.That((await PostAsync(client, "Randomize")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            using var scope = app.Services.CreateScope();
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.That(await ctx.OfficeStatuses
                .Where(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel)
                .GroupBy(s => s.ServiceWindowId)
                .AnyAsync(g => g.Count() > 1), Is.False);
        }
        await AssertRealRowsSurviveAsync(app, real);

        Assert.That((await PostAsync(client, "Clear")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        using (var scope = app.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.That(await ctx.OfficeStatuses.AnyAsync(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel), Is.False);
            Assert.That(await ctx.QueueReports.AnyAsync(r => r.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)), Is.False);
            Assert.That(await ctx.Confirmations.AnyAsync(c => c.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)), Is.False);
        }
        await AssertRealRowsSurviveAsync(app, real);
        Assert.That(await client.GetStringAsync("/Admin/Demo"), Does.Contain("Current demo rows: 0 statuses, 0 reports, 0 confirmations"));
    }

    [Test]
    public async Task Refresh_re_randomizes_only_while_a_demo_is_running()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        var (_, first, second, _) = await CreateOfficeAsync();

        using (var scope = app.Services.CreateScope())
            Assert.That(await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync(), Is.Null);
        Assert.That(await DemoStatusCountAsync(app), Is.EqualTo(0));

        Assert.That((await PostAsync(client, "Randomize")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        string posterId;
        using (var scope = app.Services.CreateScope())
            posterId = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().OfficeStatuses
                .FirstAsync(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel)).PostedByUserId;

        // Past the 240-minute threshold the demo posts have gone stale; a refresh makes them fresh again.
        db.Advance(TimeSpan.FromHours(5));
        using (var scope = app.Services.CreateScope())
        {
            var loader = scope.ServiceProvider.GetRequiredService<WindowStatusLoader>();
            var staleSnapshot = await loader.LoadAsync();
            Assert.That(staleSnapshot.Windows.Where(w => w.Window.Id == first.Id), Has.Exactly(1).Items);
            Assert.That(staleSnapshot.Windows.Single(w => w.Window.Id == first.Id).Status.State, Is.EqualTo(DisplayState.Unconfirmed));

            Assert.That(await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync(), Is.Not.Null);
            var snapshot = await loader.LoadAsync();
            var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
            var demo = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OfficeStatuses
                .Where(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel).ToListAsync();
            Assert.That(demo.Any(s => s.ServiceDate == today), Is.True);
            // A few windows are left Unconfirmed at random; every window that got a fresh post must read fresh.
            foreach (var id in new[] { first.Id, second.Id }.Where(id => demo.Any(s => s.ServiceWindowId == id && s.ServiceDate == today)))
            {
                Assert.That(snapshot.Windows.Where(w => w.Window.Id == id), Has.Exactly(1).Items);
                Assert.That(new[] { DisplayState.Open, DisplayState.Limited, DisplayState.Closed }, Does.Contain(snapshot.Windows.Single(w => w.Window.Id == id).Status.State));
            }
            foreach (var s in demo)
                Assert.That(s.PostedByUserId, Is.EqualTo(posterId));
        }

        Assert.That((await PostAsync(client, "Clear")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        using (var scope = app.Services.CreateScope())
            Assert.That(await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync(), Is.Null);
        Assert.That(await DemoStatusCountAsync(app), Is.EqualTo(0));
    }

    [Test]
    public async Task Typhoon_suspends_all_windows_and_end_preserves_real_suspensions()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(10, 0));
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        var (_, first, second, _) = await CreateOfficeAsync();
        var now = db.Clock.GetUtcNow().UtcDateTime;
        using (var scope = app.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.Suspensions.Add(new Suspension
            {
                SourceKind = SuspensionSource.Pup, Type = SuspensionType.Classes,
                Title = "Past real suspension", SourceUrl = "https://example.test/real",
                StartsAtUtc = now.AddDays(-2), EndsAtUtc = now.AddDays(-1),
                PublishedAtUtc = now.AddDays(-2), IngestedAtUtc = now.AddDays(-2),
                Origin = SuspensionOrigin.ManualEntry, ExternalId = "real-" + Guid.NewGuid().ToString("N")
            });
            await ctx.SaveChangesAsync();
        }

        try
        {
            Assert.That((await PostAsync(client, "Randomize")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That((await PostAsync(client, "Typhoon")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            using (var scope = app.Services.CreateScope())
            {
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.That(await ctx.Suspensions.CountAsync(s => s.ExternalId.StartsWith("demo-") &&
                    s.StartsAtUtc <= now && s.EndsAtUtc > now), Is.EqualTo(1));
                var loader = scope.ServiceProvider.GetRequiredService<WindowStatusLoader>();
                var snapshot = await loader.LoadAsync();
                foreach (var id in new[] { first.Id, second.Id })
                {
                    Assert.That(snapshot.Windows.Where(w => w.Window.Id == id), Has.Exactly(1).Items);
                    var status = snapshot.Windows.Single(w => w.Window.Id == id).Status;
                    Assert.That(status.State, Is.EqualTo(DisplayState.Suspended));
                    Assert.That(status.StudentReport.Hidden, Is.True);
                    Assert.That(status.StudentReport.HasRecentReport, Is.False);
                }
                Assert.That(snapshot.Banner, Is.Not.Null);
            }
            var details = await client.GetStringAsync($"/Window/{first.Id}");
            Assert.That(details, Does.Not.Contain("student-reports-heading"));
            Assert.That(await client.GetStringAsync($"/Board/Office/{first.OfficeId}"), Does.Not.Contain(StudentReportView.NoRecentReportsText));

            Assert.That((await PostAsync(client, "TyphoonEnd")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            using (var scope = app.Services.CreateScope())
            {
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.That(await ctx.Suspensions.AnyAsync(s => s.ExternalId.StartsWith("demo-")), Is.False);
                Assert.That(await ctx.Suspensions.AnyAsync(s => s.ExternalId.StartsWith("real-")), Is.True);
                var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
                Assert.That(snapshot.Windows.Where(w => w.Window.Id == first.Id), Has.Exactly(1).Items);
                Assert.That(snapshot.Windows.Single(w => w.Window.Id == first.Id).Status.State, Is.Not.EqualTo(DisplayState.Suspended));
                Assert.That(snapshot.Windows.Where(w => w.Window.Id == second.Id), Has.Exactly(1).Items);
                Assert.That(snapshot.Windows.Single(w => w.Window.Id == second.Id).Status.State, Is.Not.EqualTo(DisplayState.Suspended));
            }
        }
        finally
        {
            await PostAsync(client, "TyphoonEnd");
            await PostAsync(client, "Clear");
        }
    }

    [Test]
    public async Task Clear_ends_a_running_typhoon_simulation()
    {
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        try
        {
            Assert.That((await PostAsync(client, "Typhoon")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That((await PostAsync(client, "Clear")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            using var scope = app.Services.CreateScope();
            Assert.That(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Suspensions
                .AnyAsync(s => s.ExternalId.StartsWith("demo-")), Is.False);
        }
        finally
        {
            await PostAsync(client, "TyphoonEnd");
        }
    }

    [Test]
    public async Task Disabled_by_default_returns_404_and_writes_nothing()
    {
        using var client = await SignInAsync(db.Factory, Roles.Admin);
        await CreateOfficeAsync();
        var before = await DemoStatusCountAsync(db.Factory);
        var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Account/Login"), "/Account/Login");

        Assert.That((await client.GetAsync("/Admin/Demo")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        foreach (var action in new[] { "Randomize", "Clear", "Typhoon", "TyphoonEnd" })
        {
            var response = await client.PostAsync($"/Admin/Demo/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = token
            }));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }
        Assert.That(await DemoStatusCountAsync(db.Factory), Is.EqualTo(before));
        Assert.That(await client.GetStringAsync("/Admin/Settings"), Does.Not.Contain("Demo data"));
    }

    [TestCase(null)]
    [TestCase(Roles.OfficeRep)]
    public async Task Pages_and_posts_reject_non_admins(string? role)
    {
        await using var app = EnabledFactory();
        using var client = role is null ? NewClient(app) : await SignInAsync(app, role);
        await CreateOfficeAsync();
        var before = await DemoStatusCountAsync(app);
        var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Account/Login"), "/Account/Login");

        await AssertDeniedAsync(client, await client.GetAsync("/Admin/Demo"), role is null);
        foreach (var action in new[] { "Randomize", "Clear", "Typhoon", "TyphoonEnd" })
        {
            var response = await client.PostAsync($"/Admin/Demo/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = token
            }));
            await AssertDeniedAsync(client, response, role is null);
        }
        Assert.That(await DemoStatusCountAsync(app), Is.EqualTo(before));
    }

    // Shares the fixture's fake clock so the derived host and the fixture agree on "now". Tests call
    // DemoDataService.RefreshAsync themselves, so the background refresh loop is removed.
    private WebApplicationFactory<Program> EnabledFactory() => db.Factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("Demo:Enabled", "true");
        b.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(db.Clock);
            foreach (var d in services.Where(d => d.ImplementationType == typeof(DemoRefreshService)).ToList())
                services.Remove(d);
        });
    });

    private static HttpClient NewClient(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string action)
    {
        var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Admin/Demo"), "/Admin/Demo");
        return await client.PostAsync($"/Admin/Demo/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = token
        }));
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app, string role)
    {
        var email = $"admin-demo-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.That((await users.CreateAsync(user, "Test-Pass1!")).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, role)).Succeeded, Is.True);
        }
        var client = NewClient(app);
        var html = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login"),
            ["Email"] = email, ["Password"] = "Test-Pass1!"
        }));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return client;
    }

    private async Task<(Office Office, ServiceWindow First, ServiceWindow Second, ServiceWindow Inactive)> CreateOfficeAsync(bool officeActive = true)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office { Name = $"Demo office {Guid.NewGuid():N}", Kind = OfficeKind.Other, IsActive = officeActive };
        ServiceWindow NewWindow(bool active) => new()
        {
            Office = office, Name = $"Demo window {Guid.NewGuid():N}", RoleLabel = "Office rep", IsActive = active
        };
        var first = NewWindow(true);
        var second = NewWindow(true);
        var inactive = NewWindow(false);
        ctx.ServiceWindows.AddRange(first, second, inactive);
        await ctx.SaveChangesAsync();
        return (office, first, second, inactive);
    }

    private async Task<(int StatusId, int ReportId, int ConfirmationId)> AddRealRowsAsync(WebApplicationFactory<Program> app, int windowId)
    {
        using var scope = app.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"real-poster-{Guid.NewGuid():N}@test.local";
        var poster = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        Assert.That((await users.CreateAsync(poster, "Test-Pass1!")).Succeeded, Is.True);
        var now = db.Clock.GetUtcNow().UtcDateTime;
        var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
        var status = new OfficeStatus
        {
            ServiceWindowId = windowId, State = WindowState.Open, PostedAtUtc = now.AddMinutes(-120),
            ServiceDate = today, PostedByUserId = poster.Id, RoleLabelSnapshot = "Admin"
        };
        var report = new QueueReport
        {
            ServiceWindowId = windowId, Level = QueueLevel.Short, CreatedAtUtc = now.AddMinutes(-120),
            ServiceDate = today, DeviceHash = new string('a', 64)
        };
        var confirmation = new Confirmation
        {
            ServiceWindowId = windowId, ServiceDate = today.AddDays(-1), Matched = true,
            CreatedAtUtc = now.AddDays(-1), DeviceHash = new string('b', 64)
        };
        ctx.OfficeStatuses.Add(status);
        ctx.QueueReports.Add(report);
        ctx.Confirmations.Add(confirmation);
        await ctx.SaveChangesAsync();
        return (status.Id, report.Id, confirmation.Id);
    }

    private static async Task AssertRealRowsSurviveAsync(WebApplicationFactory<Program> app, (int StatusId, int ReportId, int ConfirmationId) real)
    {
        var (statusId, reportId, confirmationId) = real;
        using var scope = app.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await ctx.OfficeStatuses.AnyAsync(s => s.Id == statusId), Is.True);
        Assert.That(await ctx.QueueReports.AnyAsync(r => r.Id == reportId), Is.True);
        Assert.That(await ctx.Confirmations.AnyAsync(c => c.Id == confirmationId), Is.True);
    }

    private static async Task<int> DemoStatusCountAsync(WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await ctx.OfficeStatuses.CountAsync(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel);
    }

    private static async Task AssertDeniedAsync(HttpClient client, HttpResponseMessage response, bool anonymous)
    {
        if (response.StatusCode == HttpStatusCode.Forbidden && !anonymous) return;
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Does.Contain(anonymous ? "/Account/Login" : "/Account/AccessDenied"));
        if (!anonymous)
            Assert.That((await client.GetAsync(response.Headers.Location)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }
}
