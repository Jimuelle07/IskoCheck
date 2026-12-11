using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class AdminOfficeDeleteTests(DatabaseFixture db)
{
    [Fact]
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
        Assert.Contains(office.Name, await anonymous.GetStringAsync("/Board/Cards"));
        Assert.Contains($"data-window-id=\"{window.Id}\"", await anonymous.GetStringAsync($"/Board/Office/{office.Id}"));
        Assert.Contains(office.Name, await anonymous.GetStringAsync("/Map/Pins"));
        var deleteUrl = $"/Admin/Offices/Delete/{office.Id}";
        var listing = await client.GetStringAsync("/Admin/Offices");
        Assert.Contains($"Its 1 window and their status history are removed. This cannot be undone.", listing);
        var response = await client.PostAsync(deleteUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(listing, deleteUrl)
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Admin/Offices", response.Headers.Location!.ToString());
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await ctx.Offices.AnyAsync(o => o.Id == office.Id));
            Assert.False(await ctx.ServiceWindows.AnyAsync(w => w.Id == window.Id));
            Assert.False(await ctx.OfficeStatuses.AnyAsync(s => s.ServiceWindowId == window.Id));
            Assert.False(await ctx.QueueReports.AnyAsync(r => r.ServiceWindowId == window.Id));
            Assert.False(await ctx.Confirmations.AnyAsync(c => c.ServiceWindowId == window.Id));
            Assert.False(await ctx.RepWindowAssignments.AnyAsync(a => a.ServiceWindowId == window.Id));
            var retained = await ctx.UsageEvents.SingleAsync(e => e.Id == usage.Id);
            Assert.Null(retained.ServiceWindowId);
            Assert.Equal(UsageEventType.WindowViewed, retained.Type);
        }
        Assert.Contains($"{office.Name} has been deleted.", await client.GetStringAsync("/Admin/Offices"));
        Assert.DoesNotContain(office.Name, await anonymous.GetStringAsync("/Board/Cards"));
        using var deletedOffice = await anonymous.GetAsync($"/Board/Office/{office.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deletedOffice.StatusCode);
        Assert.DoesNotContain(office.Name, await anonymous.GetStringAsync("/Map/Pins"));
    }

    [Fact]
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

        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Forbidden);
        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            var location = response.Headers.Location!.ToString();
            Assert.True(location.Contains("/Account/Login", StringComparison.OrdinalIgnoreCase)
                || location.Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase));
        }
        using var verification = db.Factory.Services.CreateScope();
        var saved = verification.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await saved.Offices.AnyAsync(o => o.Id == office.Id));
    }

    private async Task<(HttpClient Client, string UserId)> SignInAsync(string role)
    {
        var email = $"office-delete-{Guid.NewGuid():N}@test.local";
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

    private static Office NewOffice() => new()
    {
        Name = $"Delete office {Guid.NewGuid():N}", Kind = OfficeKind.Other,
        Building = "Annex", Latitude = CampusBounds.CenterLat, Longitude = CampusBounds.CenterLng, IsActive = true
    };
}
