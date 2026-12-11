using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class MetricsTests(DatabaseFixture db)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadAsync_ExcludesAdminPostsFromPostDaysAndStatusAge(bool includeRepPost)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var clock = scope.ServiceProvider.GetRequiredService<ClockService>();
        // Separate future weeks keep these samples independent of other integration posts.
        var monday = new DateOnly(2026, 11, 23).AddDays(includeRepPost ? 7000 : 7007);
        var suffix = Guid.NewGuid().ToString("N");
        var rep = new ApplicationUser { UserName = $"metrics-rep-{suffix}", IsActive = true };
        var admin = new ApplicationUser { UserName = $"metrics-admin-{suffix}", IsActive = true };
        Assert.True((await users.CreateAsync(rep)).Succeeded);
        Assert.True((await users.CreateAsync(admin)).Succeeded);
        Assert.True((await users.AddToRoleAsync(rep, Roles.OfficeRep)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, Roles.Admin)).Succeeded);
        // Admin membership wins even when the same user is also a representative.
        Assert.True((await users.AddToRoleAsync(admin, Roles.OfficeRep)).Succeeded);

        var office = new Office { Name = $"Metrics Office {suffix}", Kind = OfficeKind.Other };
        var window = new ServiceWindow
        {
            Office = office, Name = $"Metrics Window {suffix}", RoleLabel = "Window representative", IsActive = true
        };
        ctx.ServiceWindows.Add(window);
        var settings = await ctx.SystemSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == 1)
            ?? new SystemSettings { ServiceHoursStart = new TimeOnly(8, 0), ServiceHoursEnd = new TimeOnly(17, 0) };
        var repPost = new OfficeStatus
        {
            ServiceWindow = window,
            PostedByUserId = rep.Id,
            ServiceDate = monday,
            PostedAtUtc = clock.ToUtc(monday.ToDateTime(settings.ServiceHoursStart)),
            // Free-text labels must not be mistaken for Identity membership.
            RoleLabelSnapshot = Roles.Admin
        };
        if (includeRepPost)
            ctx.OfficeStatuses.Add(repPost);
        ctx.OfficeStatuses.Add(new OfficeStatus
        {
            ServiceWindow = window,
            PostedByUserId = admin.Id,
            ServiceDate = monday,
            PostedAtUtc = repPost.PostedAtUtc.AddMinutes(15),
            RoleLabelSnapshot = "Window representative"
        });
        await ctx.SaveChangesAsync();

        var result = await new MetricsService(ctx, clock).LoadAsync(monday, monday.AddDays(6));
        var officeMetrics = result.OfficePostDays.Single(o => o.OfficeId == office.Id);
        Assert.Equal(includeRepPost ? 1 : 0, officeMetrics.PostDays);
        Assert.Equal(includeRepPost ? 0.2 : 0.0, officeMetrics.Ratio);
        if (includeRepPost)
        {
            var expected = MetricsService.Compute([], [repPost], [window], [office.Id], settings,
                monday, monday.AddDays(6), clock);
            Assert.Equal(expected.MedianStatusAgeMinutes, result.MedianStatusAgeMinutes);
        }
        else
        {
            Assert.Null(result.MedianStatusAgeMinutes);
        }
    }
}
