using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class AdminDemoDataTests(DatabaseFixture db)
{
    [Fact]
    public async Task Randomize_fills_windows_replaces_on_reclick_and_clear_restores_real_posts()
    {
        try
        {
            // 20 minutes into the service day: demo posts may be up to an hour old but never dated yesterday.
            db.AdvanceToNextServiceDay(new TimeOnly(0, 20));
            var (admin, adminId) = await SignInAsync(Roles.Admin);
            using var client = admin;
            var (office, first, second, inactive) = await CreateOfficeAsync();
            var nowUtc = db.Clock.GetUtcNow().UtcDateTime;
            DateOnly today;
            DateTime midnightUtc;
            using (var scope = db.Factory.Services.CreateScope())
            {
                var clock = scope.ServiceProvider.GetRequiredService<ClockService>();
                today = clock.Today();
                midnightUtc = clock.ToUtc(today.ToDateTime(TimeOnly.MinValue));
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                ctx.OfficeStatuses.Add(new OfficeStatus
                {
                    ServiceWindowId = first.Id, State = WindowState.Closed, PostedAtUtc = nowUtc.AddMinutes(-10),
                    ServiceDate = today, PostedByUserId = adminId, RoleLabelSnapshot = "Admin"
                });
                await ctx.SaveChangesAsync();
            }

            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Randomize")).StatusCode);
            Assert.Contains("Demo data ready:", await client.GetStringAsync("/Admin/Status"));

            var demoPosts = await DemoPostsForOfficeAsync(office.Id);
            Assert.Equal(2, demoPosts.Count);
            Assert.DoesNotContain(demoPosts, p => p.ServiceWindowId == inactive.Id);
            Assert.All(demoPosts, p =>
            {
                Assert.Equal(today, p.ServiceDate);
                Assert.InRange(p.PostedAtUtc, midnightUtc, nowUtc);
                Assert.Equal("Office rep", p.RoleLabelSnapshot);
            });
            using (var scope = db.Factory.Services.CreateScope())
            {
                var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
                foreach (var id in new[] { first.Id, second.Id })
                    Assert.Contains(Assert.Single(snapshot.Windows, w => w.Window.Id == id).Status.State,
                        new[] { DisplayState.Open, DisplayState.Limited, DisplayState.Closed });
            }
            Assert.Contains("% matched", await client.GetStringAsync($"/Window/{first.Id}"));
            Assert.DoesNotContain(DemoDataService.PosterEmail, await client.GetStringAsync("/Admin/Users"));

            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Randomize")).StatusCode);
            Assert.Equal(2, (await DemoPostsForOfficeAsync(office.Id)).Count);

            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Clear")).StatusCode);
            Assert.Contains("Demo data cleared:", await client.GetStringAsync("/Admin/Status"));
            using (var scope = db.Factory.Services.CreateScope())
            {
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                Assert.Null(await users.FindByEmailAsync(DemoDataService.PosterEmail));
                Assert.False(await ctx.QueueReports.AnyAsync(r => DemoDataService.DeviceHashes.Contains(r.DeviceHash)));
                Assert.False(await ctx.Confirmations.AnyAsync(c => DemoDataService.DeviceHashes.Contains(c.DeviceHash)));
                var real = Assert.Single(await ctx.OfficeStatuses.Where(s => s.ServiceWindow!.OfficeId == office.Id).ToListAsync());
                Assert.Equal(adminId, real.PostedByUserId);
                var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
                Assert.Equal(DisplayState.Closed, Assert.Single(snapshot.Windows, w => w.Window.Id == first.Id).Status.State);
            }
            Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Clear")).StatusCode);
            Assert.Contains("No demo data to clear.", await client.GetStringAsync("/Admin/Status"));
        }
        finally
        {
            await ClearDemoDataAsync();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Roles.OfficeRep)]
    public async Task Demo_actions_reject_non_admins_and_missing_antiforgery(string? role)
    {
        try
        {
            await CreateOfficeAsync();
            using (var client = role is null ? db.NewClient() : (await SignInAsync(role)).Client)
            {
                // Login supplies a valid antiforgery cookie even though these users cannot open the admin page.
                var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Account/Login"), "/Account/Login");
                foreach (var action in new[] { "Randomize", "Clear" })
                {
                    var response = await client.PostAsync($"/Admin/Status/Demo/{action}", new FormUrlEncodedContent(
                        new Dictionary<string, string> { [AntiforgeryHelper.FieldName] = token }));
                    await AssertDeniedAsync(client, response, role is null);
                }
            }
            var (admin, _) = await SignInAsync(Roles.Admin);
            using (admin)
            {
                foreach (var action in new[] { "Randomize", "Clear" })
                {
                    var response = await admin.PostAsync($"/Admin/Status/Demo/{action}",
                        new FormUrlEncodedContent(new Dictionary<string, string>()));
                    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                }
            }
            using var scope = db.Factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await users.FindByEmailAsync(DemoDataService.PosterEmail));
        }
        finally
        {
            await ClearDemoDataAsync();
        }
    }

    private async Task ClearDemoDataAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoDataService>().ClearAsync();
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, string action)
    {
        var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Admin/Status"), "/Admin/Status");
        var response = await client.PostAsync($"/Admin/Status/Demo/{action}", new FormUrlEncodedContent(
            new Dictionary<string, string> { [AntiforgeryHelper.FieldName] = token }));
        Assert.Equal("/Admin/Status", response.Headers.Location?.ToString());
        return response;
    }

    private async Task<List<OfficeStatus>> DemoPostsForOfficeAsync(int officeId)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await ctx.OfficeStatuses
            .Where(s => s.ServiceWindow!.OfficeId == officeId && s.PostedByUser!.Email == DemoDataService.PosterEmail)
            .ToListAsync();
    }

    private async Task<(HttpClient Client, string UserId)> SignInAsync(string role)
    {
        var email = $"admin-demo-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.CreateAsync(user, "Test-Pass1!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        var client = db.NewClient();
        var html = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login"),
            ["Email"] = email, ["Password"] = "Test-Pass1!"
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (client, user.Id);
    }

    private async Task<(Office Office, ServiceWindow First, ServiceWindow Second, ServiceWindow Inactive)> CreateOfficeAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office { Name = $"Demo office {Guid.NewGuid():N}", Kind = OfficeKind.Other, IsActive = true };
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

    private static async Task AssertDeniedAsync(HttpClient client, HttpResponseMessage response, bool anonymous)
    {
        if (response.StatusCode == HttpStatusCode.Forbidden && !anonymous) return;
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(anonymous ? "/Account/Login" : "/Account/AccessDenied", response.Headers.Location!.ToString());
        if (!anonymous)
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(response.Headers.Location)).StatusCode);
    }
}
