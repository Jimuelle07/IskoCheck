using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class AdminOfficeDeleteTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Admin_delete_cascades_window_history_preserves_usage_and_refreshes_public_views()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var (admin, userId) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var office = NewOffice();
        var window = new ServiceWindow
        {
            Office = office, Name = "Delete test window", IsActive = true, RoleLabel = "Office rep"
        };
        var usage = new UsageEvent();
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.ServiceWindows.Add(window);
            await ctx.SaveChangesAsync();
            var now = db.Clock.GetUtcNow().UtcDateTime;
            var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
            ctx.OfficeStatuses.Add(new OfficeStatus
            {
                ServiceWindowId = window.Id, State = WindowState.Open, PostedByUserId = userId,
                RoleLabelSnapshot = "Office rep", PostedAtUtc = now, ServiceDate = today
            });
            ctx.QueueReports.Add(new QueueReport
            {
                ServiceWindowId = window.Id, Level = QueueLevel.Short, CreatedAtUtc = now,
                ServiceDate = today, DeviceHash = new string('a', 64)
            });
            ctx.Confirmations.Add(new Confirmation
            {
                ServiceWindowId = window.Id, Matched = true, CreatedAtUtc = now,
                ServiceDate = today, DeviceHash = new string('b', 64)
            });
            ctx.RepWindowAssignments.Add(new RepWindowAssignment
            {
                ServiceWindowId = window.Id, UserId = userId
            });
            usage.Type = UsageEventType.WindowViewed;
            usage.ServiceWindowId = window.Id;
            usage.CreatedAtUtc = now;
            usage.ServiceDate = today;
            usage.DeviceHash = new string('c', 64);
            ctx.UsageEvents.Add(usage);
            await ctx.SaveChangesAsync();
        }

        using var anonymous = db.NewClient();
        await db.ResetBoardCacheAsync();
        Assert.That(await anonymous.GetStringAsync("/Board/Cards"), Does.Contain(office.Name));
        Assert.That(await anonymous.GetStringAsync($"/Board/Office/{office.Id}"), Does.Contain($"data-window-id=\"{window.Id}\""));
        Assert.That(await anonymous.GetStringAsync("/Map/Pins"), Does.Contain(office.Name));
        var deleteUrl = $"/Admin/Offices/Delete/{office.Id}";
        var listing = await client.GetStringAsync("/Admin/Offices");
        Assert.That(listing, Does.Contain($"Its 1 window and their status history are removed. This cannot be undone."));
        var response = await client.PostAsync(deleteUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(listing, deleteUrl)
        }));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Is.EqualTo("/Admin/Offices"));
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.That(await ctx.Offices.AnyAsync(o => o.Id == office.Id), Is.False);
            Assert.That(await ctx.ServiceWindows.AnyAsync(w => w.Id == window.Id), Is.False);
            Assert.That(await ctx.OfficeStatuses.AnyAsync(s => s.ServiceWindowId == window.Id), Is.False);
            Assert.That(await ctx.QueueReports.AnyAsync(r => r.ServiceWindowId == window.Id), Is.False);
            Assert.That(await ctx.Confirmations.AnyAsync(c => c.ServiceWindowId == window.Id), Is.False);
            Assert.That(await ctx.RepWindowAssignments.AnyAsync(a => a.ServiceWindowId == window.Id), Is.False);
            var retained = await ctx.UsageEvents.SingleAsync(e => e.Id == usage.Id);
            Assert.That(retained.ServiceWindowId, Is.Null);
            Assert.That(retained.Type, Is.EqualTo(UsageEventType.WindowViewed));
        }
        Assert.That(await client.GetStringAsync("/Admin/Offices"), Does.Contain($"{office.Name} has been deleted."));
        Assert.That(await anonymous.GetStringAsync("/Board/Cards"), Does.Not.Contain(office.Name));
        using var deletedOffice = await anonymous.GetAsync($"/Board/Office/{office.Id}");
        Assert.That(deletedOffice.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await anonymous.GetStringAsync("/Map/Pins"), Does.Not.Contain(office.Name));
    }

    [Test]
    public async Task Office_rep_cannot_delete_an_office()
    {
        var (rep, _) = await SignInAsync(Roles.OfficeRep);
        using var client = rep;
        var office = NewOffice();
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.Offices.Add(office);
            await ctx.SaveChangesAsync();
        }

        var response = await client.PostAsync($"/Admin/Offices/Delete/{office.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string>()));

        Assert.That(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Forbidden, Is.True);
        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            var location = response.Headers.Location!.ToString();
            Assert.That(location.Contains("/Account/Login", StringComparison.OrdinalIgnoreCase)
                || location.Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase), Is.True);
        }
        using var verification = db.Factory.Services.CreateScope();
        var saved = verification.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await saved.Offices.AnyAsync(o => o.Id == office.Id), Is.True);
    }

    private async Task<(HttpClient Client, string UserId)> SignInAsync(string role)
    {
        var email = $"office-delete-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.That((await users.CreateAsync(user, "Test-Pass1!")).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, role)).Succeeded, Is.True);
        }
        var client = db.NewClient();
        var html = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login"),
            ["Email"] = email, ["Password"] = "Test-Pass1!"
        }));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return (client, user.Id);
    }

    private static Office NewOffice() => new()
    {
        Name = $"Delete office {Guid.NewGuid():N}", Kind = OfficeKind.Other,
        Building = "Annex", Latitude = CampusBounds.CenterLat, Longitude = CampusBounds.CenterLng, IsActive = true
    };
}
