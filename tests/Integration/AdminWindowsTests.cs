using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class AdminWindowsTests(DatabaseFixture db)
{
    [Theory]
    [InlineData("/Admin/Windows")]
    [InlineData("/Admin/Windows/BoardStatuses")]
    public async Task Windows_requires_admin_for_page_and_fragment(string url)
    {
        using var anonymous = db.NewClient();
        var response = await anonymous.GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
        Assert.False(response.Headers.Contains("X-Admin-Window-Statuses"));

        var (rep, _) = await SignInAsync(Roles.OfficeRep);
        using (rep)
        {
            response = await rep.GetAsync(url);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.False(response.Headers.Contains("X-Admin-Window-Statuses"));
            var denied = await rep.GetAsync(response.Headers.Location);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
    }

    [Fact]
    public async Task Windows_matches_public_status_and_reports_without_replacing_management_forms()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var (admin, userId) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var office = NewOffice(true);
        var posted = NewWindow(office, true);
        var empty = NewWindow(office, true);
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.ServiceWindows.AddRange(posted, empty);
            await ctx.SaveChangesAsync();
            var now = db.Clock.GetUtcNow().UtcDateTime;
            var today = scope.ServiceProvider.GetRequiredService<ClockService>().Today();
            ctx.OfficeStatuses.Add(new OfficeStatus
            {
                ServiceWindowId = posted.Id, State = WindowState.Closed, CutoffReached = true,
                Note = "Counter closed", RoleLabelSnapshot = "Test office rep", PostedByUserId = userId,
                PostedAtUtc = now.AddMinutes(-10), ServiceDate = today
            });
            ctx.QueueReports.Add(new QueueReport
            {
                ServiceWindowId = posted.Id, Level = QueueLevel.Long, CreatedAtUtc = now.AddMinutes(-3),
                ServiceDate = today, DeviceHash = new string('a', 64)
            });
            await ctx.SaveChangesAsync();
        }

        var url = $"/Admin/Windows?officeId={office.Id}";
        var html = await client.GetStringAsync(url);
        Assert.Contains("Office status", html);
        Assert.Contains("Student queue", html);
        Assert.Contains(">Active</span>", html);
        Assert.Contains($"/Admin/Windows/Edit/{posted.Id}", html);
        Assert.Contains($"/Admin/Windows/Deactivate/{posted.Id}", html);
        Assert.Contains(AntiforgeryHelper.FieldName, html);
        await db.ResetBoardCacheAsync();
        var board = await db.NewClient().GetStringAsync($"/Board/Office/{office.Id}");
        var adminBlock = Region(html, posted.Id);
        var boardBlock = Card(board, posted.Id);
        foreach (var text in new[] { "Closed", "Counter closed", "Queue cut-off reached", "10 min ago",
                     "Long", "Student-reported", "3 min ago", "1 report today", "Reported after the office posted Closed" })
        {
            Assert.Contains(text, adminBlock);
            Assert.Contains(text, boardBlock);
        }
        Assert.Contains("No official post yet", Region(html, empty.Id));
        Assert.Contains("No recent student reports", Region(html, empty.Id));

        var fragmentUrl = $"/Admin/Windows/BoardStatuses?officeId={office.Id}";
        var response = await client.GetAsync(fragmentUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("1", Assert.Single(response.Headers.GetValues("X-Admin-Window-Statuses")));
        var fragment = await response.Content.ReadAsStringAsync();
        Assert.Equal(adminBlock, Region(fragment, posted.Id));
        Assert.DoesNotContain("<form", fragment);

        Assert.DoesNotContain(userId, fragment);
        // The next GET reflects resolver staleness, without an event or a new post.
        db.Advance(TimeSpan.FromHours(5));
        fragment = await client.GetStringAsync(fragmentUrl);
        await db.ResetBoardCacheAsync();
        board = await db.NewClient().GetStringAsync($"/Board/Office/{office.Id}");
        Assert.Contains("Unconfirmed today", Region(fragment, posted.Id));
        Assert.Contains("Unconfirmed today", Card(board, posted.Id));
        Assert.DoesNotContain("status-closed", Region(fragment, posted.Id));
        Assert.Contains("No recent student reports", Region(fragment, posted.Id));

        int suspensionId;
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = db.Clock.GetUtcNow().UtcDateTime;
            var suspension = new Suspension
            {
                Title = "Test suspension", SourceKind = SuspensionSource.Pup,
                SourceUrl = "https://example.test/advisory", Type = SuspensionType.Classes,
                StartsAtUtc = now, EndsAtUtc = now.AddHours(1), PublishedAtUtc = now,
                IngestedAtUtc = now, ExternalId = Guid.NewGuid().ToString("N")
            };
            ctx.Suspensions.Add(suspension);
            await ctx.SaveChangesAsync();
            suspensionId = suspension.Id;
        }
        try
        {
            fragment = await client.GetStringAsync(fragmentUrl);
            await db.ResetBoardCacheAsync();
            board = await db.NewClient().GetStringAsync($"/Board/Office/{office.Id}");
            Assert.Contains("Suspended (official)", Region(fragment, posted.Id));
            Assert.Contains("Suspended (official)", Card(board, posted.Id));
            Assert.DoesNotContain("Counter closed", Region(fragment, posted.Id));
        }
        finally
        {
            // An active suspension overrides every card, so it must not outlive this test.
            using var scope = db.Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Suspensions.Where(s => s.Id == suspensionId).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Windows_keeps_hidden_inventory_and_filters_page_and_fragment_by_office()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var (admin, _) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var activeOffice = NewOffice(true);
        var inactive = NewWindow(activeOffice, false);
        var hiddenParent = NewWindow(NewOffice(false), true);
        var visible = NewWindow(activeOffice, true);
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.ServiceWindows.AddRange(inactive, hiddenParent, visible);
            await ctx.SaveChangesAsync();
        }
        var page = await client.GetStringAsync("/Admin/Windows");
        var board = await db.NewClient().GetStringAsync($"/Board/Office/{activeOffice.Id}");
        Assert.Contains($"data-window-id=\"{visible.Id}\"", board);
        using var hiddenOffice = await db.NewClient().GetAsync($"/Board/Office/{hiddenParent.OfficeId}");
        Assert.Equal(HttpStatusCode.NotFound, hiddenOffice.StatusCode);
        foreach (var window in new[] { inactive, hiddenParent })
        {
            Assert.Contains("Not on public board", Region(page, window.Id));
            Assert.DoesNotContain("Unconfirmed", Region(page, window.Id));
            Assert.DoesNotContain($"data-window-id=\"{window.Id}\"", board);
        }
        Assert.Contains("Unconfirmed today", Region(page, visible.Id));
        Assert.Contains($"/Admin/Windows/Reactivate/{inactive.Id}", page);
        foreach (var path in new[] { "/Admin/Windows", "/Admin/Windows/BoardStatuses" })
        {
            var filtered = await client.GetStringAsync($"{path}?officeId={activeOffice.Id}");
            Assert.Contains($"data-window-status-id=\"{inactive.Id}\"", filtered);
            Assert.DoesNotContain($"data-window-status-id=\"{hiddenParent.Id}\"", filtered);
            Assert.Contains($"data-window-status-id=\"{visible.Id}\"", filtered);
        }

        // A window removed from public eligibility must clear its previous resolved state.
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var office = await ctx.Offices.SingleAsync(o => o.Id == activeOffice.Id);
            office.IsActive = false;
            var window = await ctx.ServiceWindows.SingleAsync(w => w.Id == inactive.Id);
            window.IsActive = true;
            await ctx.SaveChangesAsync();
        }
        var fragment = await client.GetStringAsync($"/Admin/Windows/BoardStatuses?officeId={activeOffice.Id}");
        Assert.Contains("Not on public board", Region(fragment, inactive.Id));
        Assert.DoesNotContain("status-unconfirmed", Region(fragment, inactive.Id));
        Assert.Contains("Not on public board", Region(fragment, visible.Id));
        Assert.DoesNotContain("status-unconfirmed", Region(fragment, visible.Id));
    }

    private async Task<(HttpClient Client, string UserId)> SignInAsync(string role)
    {
        var email = $"admin-windows-{Guid.NewGuid():N}@test.local";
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

    private static Office NewOffice(bool active) => new()
    {
        Name = $"Admin parity office {Guid.NewGuid():N}", Kind = OfficeKind.Other,
        Building = "Annex", Latitude = 14.5979m, Longitude = 121.0085m, IsActive = active
    };

    private static ServiceWindow NewWindow(Office office, bool active) => new()
    {
        Office = office, Name = $"Parity window {Guid.NewGuid():N}", IsActive = active, RoleLabel = "Test office rep"
    };

    private static string Region(string html, int id) => Block(html, $"data-window-status-id=\"{id}\"", "</div>");
    private static string Card(string html, int id) => Block(html, $"data-window-id=\"{id}\"", "</article>");

    private static string Block(string html, string marker, string endTag)
    {
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing {marker}");
        var end = html.IndexOf(endTag, start, StringComparison.Ordinal);
        Assert.True(end >= 0);
        return html[start..end];
    }
}
