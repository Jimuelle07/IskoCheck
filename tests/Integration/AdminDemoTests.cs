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

[Collection("Integration")]
public class AdminDemoTests(DatabaseFixture db)
{
    [Fact]
    public async Task Randomize_posts_one_fresh_demo_status_per_eligible_window()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(10, 0));
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        var (_, first, second, inactive) = await CreateOfficeAsync();
        var (_, closedWindow, _, _) = await CreateOfficeAsync(officeActive: false);

        var response = await PostAsync(client, "Randomize");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Admin/Demo", response.Headers.Location!.ToString());

        using var scope = app.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
        var nowUtc = db.Clock.GetUtcNow().UtcDateTime;
        var threshold = await ctx.SystemSettings.Where(s => s.Id == 1)
            .Select(s => (int?)s.StalenessThresholdMinutes).SingleOrDefaultAsync() ?? 240;

        var eligible = await ctx.ServiceWindows.Where(w => w.IsActive && w.Office!.IsActive).Select(w => w.Id).ToListAsync();
        Assert.Contains(first.Id, eligible);
        Assert.Contains(second.Id, eligible);
        var demo = await ctx.OfficeStatuses.Where(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel).ToListAsync();
        Assert.All(demo.GroupBy(s => s.ServiceWindowId), group => Assert.Single(group));
        Assert.DoesNotContain(demo, s => s.ServiceWindowId == inactive.Id || s.ServiceWindowId == closedWindow.Id);
        Assert.All(demo, s =>
        {
            Assert.InRange(s.ServiceDate, today.AddDays(-1), today);
            if (s.ServiceDate == today) Assert.InRange(s.PostedAtUtc, nowUtc.AddMinutes(-threshold), nowUtc);
            else Assert.Equal(today.AddDays(-1), s.ServiceDate);
            Assert.True(s.Note is null || s.Note.Length <= 140);
        });

        var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
        var unconfirmed = snapshot.Windows.Where(w => w.Status.State == DisplayState.Unconfirmed).Select(w => w.Window.Id).ToHashSet();
        var reports = await ctx.QueueReports.Where(r => r.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)).ToListAsync();
        Assert.All(reports, r =>
        {
            Assert.Equal(64, r.DeviceHash.Length);
            Assert.Equal(today, r.ServiceDate);
            Assert.DoesNotContain(r.ServiceWindowId, unconfirmed);
        });

        var demoConfirmations = await ctx.Confirmations
            .Where(c => c.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)).ToListAsync();
        Assert.All(demoConfirmations, c =>
        {
            Assert.Equal(64, c.DeviceHash.Length);
            Assert.Contains(c.ServiceWindowId, eligible);
            Assert.InRange(c.ServiceDate, today.AddDays(-30), today.AddDays(-1));
        });
        // Demo seeds past days' confirmations as sample "Did the previous report match?" answers.
        Assert.InRange(demoConfirmations.Count(c => c.ServiceWindowId == first.Id || c.ServiceWindowId == second.Id), 6, 24);

        var page = await client.GetStringAsync("/Admin/Demo");
        Assert.Contains("Demo data created:", page);
        Assert.DoesNotContain("An official suspension is active", page);
        snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
        foreach (var window in snapshot.Windows.Where(w => eligible.Contains(w.Window.Id)))
        {
            var status = demo.SingleOrDefault(s => s.ServiceWindowId == window.Window.Id);
            Assert.Equal(status is null || status.ServiceDate < today ? DisplayState.Unconfirmed : status.State switch
            {
                WindowState.Open => DisplayState.Open,
                WindowState.Limited => DisplayState.Limited,
                _ => DisplayState.Closed
            }, window.Status.State);
        }

        // Other tests in the collection read the shared board; leave no demo rows behind.
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Clear")).StatusCode);
    }

    [Fact]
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
            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Randomize")).StatusCode);
            using var scope = app.Services.CreateScope();
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await ctx.OfficeStatuses
                .Where(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel)
                .GroupBy(s => s.ServiceWindowId)
                .AnyAsync(g => g.Count() > 1));
        }
        await AssertRealRowsSurviveAsync(app, real);

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Clear")).StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await ctx.OfficeStatuses.AnyAsync(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel));
            Assert.False(await ctx.QueueReports.AnyAsync(r => r.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)));
            Assert.False(await ctx.Confirmations.AnyAsync(c => c.DeviceHash.StartsWith(DemoDataService.DeviceHashPrefix)));
        }
        await AssertRealRowsSurviveAsync(app, real);
        Assert.Contains("Current demo rows: 0 statuses, 0 reports, 0 confirmations", await client.GetStringAsync("/Admin/Demo"));
    }

    [Fact]
    public async Task Refresh_re_randomizes_only_while_a_demo_is_running()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        var (_, first, second, _) = await CreateOfficeAsync();

        using (var scope = app.Services.CreateScope())
            Assert.Null(await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync());
        Assert.Equal(0, await DemoStatusCountAsync(app));

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Randomize")).StatusCode);
        string posterId;
        using (var scope = app.Services.CreateScope())
            posterId = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().OfficeStatuses
                .FirstAsync(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel)).PostedByUserId;

        // Past the 240-minute threshold the demo posts have gone stale; a refresh makes them fresh again.
        db.Advance(TimeSpan.FromHours(5));
        using (var scope = app.Services.CreateScope())
        {
            var loader = scope.ServiceProvider.GetRequiredService<WindowStatusLoader>();
            Assert.Equal(DisplayState.Unconfirmed,
                Assert.Single((await loader.LoadAsync()).Windows, w => w.Window.Id == first.Id).Status.State);

            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync());
            var snapshot = await loader.LoadAsync();
            var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
            var demo = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OfficeStatuses
                .Where(s => s.RoleLabelSnapshot == DemoDataService.RoleLabel).ToListAsync();
            Assert.Contains(demo, s => s.ServiceDate == today);
            // A few windows are left Unconfirmed at random; every window that got a fresh post must read fresh.
            foreach (var id in new[] { first.Id, second.Id }.Where(id => demo.Any(s => s.ServiceWindowId == id && s.ServiceDate == today)))
                Assert.Contains(Assert.Single(snapshot.Windows, w => w.Window.Id == id).Status.State,
                    new[] { DisplayState.Open, DisplayState.Limited, DisplayState.Closed });
            Assert.All(demo, s => Assert.Equal(posterId, s.PostedByUserId));
        }

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Clear")).StatusCode);
        using (var scope = app.Services.CreateScope())
            Assert.Null(await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync());
        Assert.Equal(0, await DemoStatusCountAsync(app));
    }

    [Fact]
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
            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Randomize")).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Typhoon")).StatusCode);
            using (var scope = app.Services.CreateScope())
            {
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Equal(1, await ctx.Suspensions.CountAsync(s => s.ExternalId.StartsWith("demo-") &&
                    s.StartsAtUtc <= now && s.EndsAtUtc > now));
                var loader = scope.ServiceProvider.GetRequiredService<WindowStatusLoader>();
                var snapshot = await loader.LoadAsync();
                foreach (var id in new[] { first.Id, second.Id })
                {
                    var status = Assert.Single(snapshot.Windows, w => w.Window.Id == id).Status;
                    Assert.Equal(DisplayState.Suspended, status.State);
                    Assert.True(status.StudentReport.Hidden);
                    Assert.False(status.StudentReport.HasRecentReport);
                }
                Assert.NotNull(snapshot.Banner);
            }
            var details = await client.GetStringAsync($"/Window/{first.Id}");
            Assert.DoesNotContain("student-reports-heading", details);
            Assert.DoesNotContain(StudentReportView.NoRecentReportsText, await client.GetStringAsync($"/Board/Office/{first.OfficeId}"));

            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "TyphoonEnd")).StatusCode);
            using (var scope = app.Services.CreateScope())
            {
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.False(await ctx.Suspensions.AnyAsync(s => s.ExternalId.StartsWith("demo-")));
                Assert.True(await ctx.Suspensions.AnyAsync(s => s.ExternalId.StartsWith("real-")));
                var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
                Assert.NotEqual(DisplayState.Suspended, Assert.Single(snapshot.Windows, w => w.Window.Id == first.Id).Status.State);
                Assert.NotEqual(DisplayState.Suspended, Assert.Single(snapshot.Windows, w => w.Window.Id == second.Id).Status.State);
            }
        }
        finally
        {
            await PostAsync(client, "TyphoonEnd");
            await PostAsync(client, "Clear");
        }
    }

    [Fact]
    public async Task Clear_ends_a_running_typhoon_simulation()
    {
        await using var app = EnabledFactory();
        using var client = await SignInAsync(app, Roles.Admin);
        try
        {
            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Typhoon")).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Clear")).StatusCode);
            using var scope = app.Services.CreateScope();
            Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Suspensions
                .AnyAsync(s => s.ExternalId.StartsWith("demo-")));
        }
        finally
        {
            await PostAsync(client, "TyphoonEnd");
        }
    }

    [Fact]
    public async Task Disabled_by_default_returns_404_and_writes_nothing()
    {
        using var client = await SignInAsync(db.Factory, Roles.Admin);
        await CreateOfficeAsync();
        var before = await DemoStatusCountAsync(db.Factory);
        var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Account/Login"), "/Account/Login");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Admin/Demo")).StatusCode);
        foreach (var action in new[] { "Randomize", "Clear", "Typhoon", "TyphoonEnd" })
        {
            var response = await client.PostAsync($"/Admin/Demo/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = token
            }));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        Assert.Equal(before, await DemoStatusCountAsync(db.Factory));
        Assert.DoesNotContain("Demo data", await client.GetStringAsync("/Admin/Settings"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Roles.OfficeRep)]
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
        Assert.Equal(before, await DemoStatusCountAsync(app));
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
            Assert.True((await users.CreateAsync(user, "Test-Pass1!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        var client = NewClient(app);
        var html = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login"),
            ["Email"] = email, ["Password"] = "Test-Pass1!"
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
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
        Assert.True((await users.CreateAsync(poster, "Test-Pass1!")).Succeeded);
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
        Assert.True(await ctx.OfficeStatuses.AnyAsync(s => s.Id == statusId));
        Assert.True(await ctx.QueueReports.AnyAsync(r => r.Id == reportId));
        Assert.True(await ctx.Confirmations.AnyAsync(c => c.Id == confirmationId));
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
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(anonymous ? "/Account/Login" : "/Account/AccessDenied", response.Headers.Location!.ToString());
        if (!anonymous)
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(response.Headers.Location)).StatusCode);
    }
}
