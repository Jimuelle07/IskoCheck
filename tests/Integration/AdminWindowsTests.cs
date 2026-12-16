using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class AdminWindowsTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [TestCase("/Admin/Windows")]
    [TestCase("/Admin/Windows/BoardStatuses")]
    public async Task Windows_requires_admin_for_page_and_fragment(string url)
    {
        using var anonymous = db.NewClient();
        var response = await anonymous.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
        Assert.That(response.Headers.Contains("X-Admin-Window-Statuses"), Is.False);

        var (rep, _) = await SignInAsync(Roles.OfficeRep);
        using (rep)
        {
            response = await rep.GetAsync(url);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(response.Headers.Contains("X-Admin-Window-Statuses"), Is.False);
            var denied = await rep.GetAsync(response.Headers.Location);
            Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }
    }

    [Test]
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
        Assert.That(html, Does.Contain("Office status"));
        Assert.That(html, Does.Contain("Student queue"));
        Assert.That(html, Does.Contain(">Active</span>"));
        Assert.That(html, Does.Contain($"/Admin/Windows/Edit/{posted.Id}"));
        Assert.That(html, Does.Contain($"/Admin/Windows/Deactivate/{posted.Id}"));
        Assert.That(html, Does.Contain(AntiforgeryHelper.FieldName));
        await db.ResetBoardCacheAsync();
        var board = await db.NewClient().GetStringAsync($"/Board/Office/{office.Id}");
        var adminBlock = Region(html, posted.Id);
        var boardBlock = Card(board, posted.Id);
        foreach (var text in new[] { "Closed", "Counter closed", "Queue cut-off reached", "10 min ago",
                     "Long", "Student-reported", "3 min ago", "1 report today", "Reported after the office posted Closed" })
        {
            Assert.That(adminBlock, Does.Contain(text));
            Assert.That(boardBlock, Does.Contain(text));
        }
        Assert.That(Region(html, empty.Id), Does.Contain("No official post yet"));
        Assert.That(Region(html, empty.Id), Does.Contain("No recent student reports"));

        var fragmentUrl = $"/Admin/Windows/BoardStatuses?officeId={office.Id}";
        var response = await client.GetAsync(fragmentUrl);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.GetValues("X-Admin-Window-Statuses"), Is.EqualTo(new[] { "1" }));
        var fragment = await response.Content.ReadAsStringAsync();
        Assert.That(Region(fragment, posted.Id), Is.EqualTo(adminBlock));
        Assert.That(fragment, Does.Not.Contain("<form"));

        Assert.That(fragment, Does.Not.Contain(userId));
        // The next GET reflects resolver staleness, without an event or a new post.
        db.Advance(TimeSpan.FromHours(5));
        fragment = await client.GetStringAsync(fragmentUrl);
        await db.ResetBoardCacheAsync();
        board = await db.NewClient().GetStringAsync($"/Board/Office/{office.Id}");
        Assert.That(Region(fragment, posted.Id), Does.Contain("Unconfirmed today"));
        Assert.That(Card(board, posted.Id), Does.Contain("Unconfirmed today"));
        Assert.That(Region(fragment, posted.Id), Does.Not.Contain("status-closed"));
        Assert.That(Region(fragment, posted.Id), Does.Contain("No recent student reports"));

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
            Assert.That(Region(fragment, posted.Id), Does.Contain("Suspended (official)"));
            Assert.That(Card(board, posted.Id), Does.Contain("Suspended (official)"));
            Assert.That(Region(fragment, posted.Id), Does.Not.Contain("Counter closed"));
        }
        finally
        {
            // An active suspension overrides every card, so it must not outlive this test.
            using var scope = db.Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Suspensions.Where(s => s.Id == suspensionId).ExecuteDeleteAsync();
        }
    }

    [Test]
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
        Assert.That(board, Does.Contain($"data-window-id=\"{visible.Id}\""));
        using var hiddenOffice = await db.NewClient().GetAsync($"/Board/Office/{hiddenParent.OfficeId}");
        Assert.That(hiddenOffice.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        foreach (var window in new[] { inactive, hiddenParent })
        {
            Assert.That(Region(page, window.Id), Does.Contain("Not on public board"));
            Assert.That(Region(page, window.Id), Does.Not.Contain("Unconfirmed"));
            Assert.That(board, Does.Not.Contain($"data-window-id=\"{window.Id}\""));
        }
        Assert.That(Region(page, visible.Id), Does.Contain("Unconfirmed today"));
        Assert.That(page, Does.Contain($"/Admin/Windows/Reactivate/{inactive.Id}"));
        foreach (var path in new[] { "/Admin/Windows", "/Admin/Windows/BoardStatuses" })
        {
            var filtered = await client.GetStringAsync($"{path}?officeId={activeOffice.Id}");
            Assert.That(filtered, Does.Contain($"data-window-status-id=\"{inactive.Id}\""));
            Assert.That(filtered, Does.Not.Contain($"data-window-status-id=\"{hiddenParent.Id}\""));
            Assert.That(filtered, Does.Contain($"data-window-status-id=\"{visible.Id}\""));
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
        Assert.That(Region(fragment, inactive.Id), Does.Contain("Not on public board"));
        Assert.That(Region(fragment, inactive.Id), Does.Not.Contain("status-unconfirmed"));
        Assert.That(Region(fragment, visible.Id), Does.Contain("Not on public board"));
        Assert.That(Region(fragment, visible.Id), Does.Not.Contain("status-unconfirmed"));
    }

    private async Task<(HttpClient Client, string UserId)> SignInAsync(string role)
    {
        var email = $"admin-windows-{Guid.NewGuid():N}@test.local";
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
        Assert.That(start >= 0, Is.True, $"Missing {marker}");
        var end = html.IndexOf(endTag, start, StringComparison.Ordinal);
        Assert.That(end >= 0, Is.True);
        return html[start..end];
    }
}
