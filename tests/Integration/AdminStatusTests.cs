using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class AdminStatusTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Bulk_posts_to_active_windows_and_public_snapshot_reflects_status()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var (admin, userId) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var (office, first, second, inactive) = await CreateOfficeAsync();
        var response = await PostAsync(client, office.Id, "All", new()
        {
            ["State"] = "Open", ["Note"] = "  Serving students  ", ["CutoffReached"] = "true"
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Is.EqualTo($"/Admin/Status/{office.Id}"));

        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = new[] { first.Id, second.Id, inactive.Id };
        var posts = await ctx.OfficeStatuses.Where(s => ids.Contains(s.ServiceWindowId)).ToListAsync();
        Assert.That(posts.Count, Is.EqualTo(2));
        Assert.That(posts.Any(p => p.ServiceWindowId == inactive.Id), Is.False);
        foreach (var p in posts)
        {
            Assert.That(p.State, Is.EqualTo(WindowState.Open));
            Assert.That(p.Note, Is.EqualTo("Serving students"));
            Assert.That(p.CutoffReached, Is.True);
            Assert.That(p.PostedByUserId, Is.EqualTo(userId));
            Assert.That(p.RoleLabelSnapshot, Is.EqualTo("Admin"));
            Assert.That(p.ServiceDate, Is.EqualTo(scope.ServiceProvider.GetRequiredService<ClockService>().Today()));
            Assert.That(p.PostedAtUtc, Is.EqualTo(db.Clock.GetUtcNow().UtcDateTime));
        }
        var snapshot = await scope.ServiceProvider.GetRequiredService<WindowStatusLoader>().LoadAsync();
        foreach (var id in new[] { first.Id, second.Id })
        {
            Assert.That(snapshot.Windows.Where(w => w.Window.Id == id), Has.Exactly(1).Items);
            var status = snapshot.Windows.Single(w => w.Window.Id == id).Status;
            Assert.That(status.State, Is.EqualTo(DisplayState.Open));
            Assert.That(status.Note, Is.EqualTo("Serving students"));
            Assert.That(status.CutoffReached, Is.True);
        }
        Assert.That(snapshot.Windows.Any(w => w.Window.Id == inactive.Id), Is.False);
        Assert.That(await client.GetStringAsync($"/Admin/Status/{office.Id}"), Does.Contain("2 windows set to Open."));
    }

    [Test]
    public async Task Individual_override_changes_only_the_selected_window()
    {
        var (admin, userId) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var (office, first, second, inactive) = await CreateOfficeAsync();
        var response = await PostAsync(client, office.Id, "Window", new()
        {
            ["ServiceWindowId"] = first.Id.ToString(), ["State"] = "Limited", ["Note"] = "  "
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = new[] { first.Id, second.Id, inactive.Id };
        var posts = await ctx.OfficeStatuses.Where(s => ids.Contains(s.ServiceWindowId)).ToListAsync();
        Assert.That(posts, Has.Exactly(1).Items);
        var post = posts.Single();
        Assert.That(post.ServiceWindowId, Is.EqualTo(first.Id));
        Assert.That(post.State, Is.EqualTo(WindowState.Limited));
        Assert.That(post.Note, Is.Null);
        Assert.That(post.CutoffReached, Is.False);
        Assert.That(post.RoleLabelSnapshot, Is.EqualTo("Admin"));
        Assert.That(post.PostedByUserId, Is.EqualTo(userId));
    }

    [TestCase(null)]
    [TestCase(Roles.OfficeRep)]
    public async Task Pages_and_posts_reject_non_admins(string? role)
    {
        using var client = role is null ? db.NewClient() : (await SignInAsync(role)).Client;
        var (office, first, _, _) = await CreateOfficeAsync();
        // Login supplies a valid antiforgery cookie even though these users cannot open the admin form.
        var token = AntiforgeryHelper.ExtractToken(await client.GetStringAsync("/Account/Login"), "/Account/Login");
        foreach (var url in new[] { "/Admin/Status", $"/Admin/Status/{office.Id}" })
            await AssertDeniedAsync(client, await client.GetAsync(url), role is null);
        foreach (var action in new[] { "All", "Window" })
        {
            var response = await client.PostAsync($"/Admin/Status/{office.Id}/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = token, ["State"] = "Open", ["ServiceWindowId"] = first.Id.ToString()
            }));
            await AssertDeniedAsync(client, response, role is null);
        }
        Assert.That(await PostsForOfficeAsync(office.Id), Is.Empty);
    }

    [Test]
    public async Task Individual_post_rejects_a_window_from_another_office()
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var (office, _, _, _) = await CreateOfficeAsync();
        var (other, foreign, _, _) = await CreateOfficeAsync();
        var response = await PostAsync(client, office.Id, "Window", new()
        {
            ["ServiceWindowId"] = foreign.Id.ToString(), ["State"] = "Open"
        });
        await AssertDeniedAsync(client, response, anonymous: false);
        Assert.That(await PostsForOfficeAsync(office.Id), Is.Empty);
        Assert.That(await PostsForOfficeAsync(other.Id), Is.Empty);
    }

    [TestCase("All", "7", "short")]
    [TestCase("Window", "", "short")]
    [TestCase("All", "Open", null)]
    public async Task Invalid_input_does_not_save(string action, string state, string? note)
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var (office, first, _, _) = await CreateOfficeAsync();
        var response = await PostAsync(client, office.Id, action, new()
        {
            ["ServiceWindowId"] = first.Id.ToString(), ["State"] = state, ["Note"] = note ?? new string('x', 141)
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(await PostsForOfficeAsync(office.Id), Is.Empty);
        Assert.That(await client.GetStringAsync($"/Admin/Status/{office.Id}"), Does.Contain("Your post was not saved"));
    }

    [Test]
    public async Task Inactive_targets_and_inactive_admin_cannot_post()
    {
        var (admin, userId) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var (office, first, _, inactive) = await CreateOfficeAsync();
        var html = await client.GetStringAsync($"/Admin/Status/{office.Id}");
        var token = AntiforgeryHelper.ExtractToken(html, "office status");
        async Task<HttpResponseMessage> Post(string action, int windowId) => await client.PostAsync(
            $"/Admin/Status/{office.Id}/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = token, ["ServiceWindowId"] = windowId.ToString(), ["State"] = "Open"
            }));
        await AssertDeniedAsync(client, await Post("Window", inactive.Id), anonymous: false);
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await ctx.Offices.FindAsync(office.Id))!.IsActive = false;
            await ctx.SaveChangesAsync();
        }
        Assert.That((await Post("All", first.Id)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await ctx.Offices.FindAsync(office.Id))!.IsActive = true;
            (await ctx.Users.FindAsync(userId))!.IsActive = false;
            await ctx.SaveChangesAsync();
        }
        await AssertDeniedAsync(client, await Post("All", first.Id), anonymous: true);
        Assert.That(await PostsForOfficeAsync(office.Id), Is.Empty);
    }

    [Test]
    public async Task Posting_requires_antiforgery_token()
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        using var client = admin;
        var (office, first, _, _) = await CreateOfficeAsync();
        foreach (var action in new[] { "All", "Window" })
        {
            var response = await client.PostAsync($"/Admin/Status/{office.Id}/{action}", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["ServiceWindowId"] = first.Id.ToString(), ["State"] = "Open"
            }));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
        Assert.That(await PostsForOfficeAsync(office.Id), Is.Empty);
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, int officeId, string action, Dictionary<string, string> fields)
    {
        var url = $"/Admin/Status/{officeId}";
        fields[AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(await client.GetStringAsync(url), url);
        return await client.PostAsync($"{url}/{action}", new FormUrlEncodedContent(fields));
    }

    private async Task<(HttpClient Client, string UserId)> SignInAsync(string role)
    {
        var email = $"admin-status-{Guid.NewGuid():N}@test.local";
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

    private async Task<(Office Office, ServiceWindow First, ServiceWindow Second, ServiceWindow Inactive)> CreateOfficeAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office { Name = $"Status office {Guid.NewGuid():N}", Kind = OfficeKind.Other, IsActive = true };
        ServiceWindow NewWindow(bool active) => new()
        {
            Office = office, Name = $"Status window {Guid.NewGuid():N}", RoleLabel = "Office rep", IsActive = active
        };
        var first = NewWindow(true);
        var second = NewWindow(true);
        var inactive = NewWindow(false);
        ctx.ServiceWindows.AddRange(first, second, inactive);
        await ctx.SaveChangesAsync();
        return (office, first, second, inactive);
    }

    private async Task<List<OfficeStatus>> PostsForOfficeAsync(int officeId)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await ctx.OfficeStatuses.Where(s => s.ServiceWindow!.OfficeId == officeId).ToListAsync();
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
