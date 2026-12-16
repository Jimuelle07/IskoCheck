using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class PostStatusTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestPassword = "Test-Pass1!";
    private const string RoleLabel = "Registrar window rep";

    [Test]
    public async Task PostStatus_AssignedRep_AppearsOnBoard()
    {
        var (_, windowA, _) = await CreateOfficeWithWindowsAsync();
        var (client, userId, email) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);

        var response = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Open"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith("/Rep"));

        var statusRows = await StatusesForAsync(windowA);
        Assert.That(statusRows, Has.Exactly(1).Items);
        var row = statusRows.Single();
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        Assert.That(row.State, Is.EqualTo(WindowState.Open));
        Assert.That(row.ServiceDate, Is.EqualTo(clock.Today()));
        Assert.That(row.PostedAtUtc, Is.EqualTo(time.GetUtcNow().UtcDateTime));
        Assert.That(row.PostedByUserId, Is.EqualTo(userId));
        Assert.That(row.RoleLabelSnapshot, Is.EqualTo(RoleLabel));
        Assert.That(row.Note, Is.Null);
        Assert.That(row.CutoffReached, Is.False);

        var board = await BoardHtmlAsync(windowA);
        var card = CardHtml(board, windowA);
        Assert.That(card, Does.Contain("Open"));
        Assert.That(card, Does.Contain($"Official office · {RoleLabel}"));
        Assert.That(board, Does.Not.Contain(email));
        Assert.That(board, Does.Not.Contain(userId));

        var repPage = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.That(repPage, Does.Contain("Status posted for"));
    }

    [Test]
    public async Task PostStatus_TodaysPost_PrefillsRepForm()
    {
        var (_, windowA, _) = await CreateOfficeWithWindowsAsync();
        var (client, userId, _) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);

        var post = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Open",
            ["Note"] = "Returns ready after lunch",
            ["CutoffReached"] = "true"
        });
        Assert.That(post.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var html = await client.GetStringAsync("/Rep");
        Assert.That(html, Does.Match($@"<input(?=[^>]*id=""window-{windowA}-state-open"")(?=[^>]*checked=""checked"")[^>]*>"));
        Assert.That(html, Does.Contain("value=\"Returns ready after lunch\""));
        Assert.That(html, Does.Match($@"<input(?=[^>]*id=""window-{windowA}-cutoff"")(?=[^>]*checked=""checked"")[^>]*>"));
        Assert.That(html, Does.Contain("Current: Open · posted"));
    }

    [Test]
    public async Task PostStatus_NoteAndCutoff_ShownOnBoard()
    {
        var (_, windowA, _) = await CreateOfficeWithWindowsAsync();
        var (client, userId, _) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);

        var first = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Open",
            ["Note"] = "  System down, back at 2 PM  ",
            ["CutoffReached"] = "true"
        });
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var statusRows = await StatusesForAsync(windowA);
        Assert.That(statusRows, Has.Exactly(1).Items);
        var row = statusRows.Single();
        Assert.That(row.Note, Is.EqualTo("System down, back at 2 PM"));
        Assert.That(row.CutoffReached, Is.True);

        var card = CardHtml(await BoardHtmlAsync(windowA), windowA);
        Assert.That(card, Does.Contain("System down, back at 2 PM"));
        Assert.That(card, Does.Contain("Queue cut-off reached"));

        var second = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Closed",
            ["Note"] = "<b>x</b>"
        });
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That((await StatusesForAsync(windowA)).Count, Is.EqualTo(2));

        card = CardHtml(await BoardHtmlAsync(windowA), windowA);
        Assert.That(card, Does.Contain("Closed"));
        Assert.That(card, Does.Not.Contain("Queue cut-off reached"));
        Assert.That(card, Does.Contain("&lt;b&gt;x&lt;/b&gt;"));
        Assert.That(card, Does.Not.Contain("<b>x</b>"));
    }

    [Test]
    public async Task PostStatus_UnassignedWindow_Returns403AndSavesNothing()
    {
        var (_, windowA, windowB) = await CreateOfficeWithWindowsAsync();
        var (client, userId, _) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);
        var countBefore = await TotalStatusCountAsync();

        var response = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowB.ToString(),
            ["State"] = "Open"
        });

        await AssertForbiddenAsync(client, response);
        Assert.That(await TotalStatusCountAsync(), Is.EqualTo(countBefore));
        Assert.That(await StatusesForAsync(windowB), Is.Empty);

        var windowBName = await WindowNameAsync(windowB);
        var repPage = await (await client.GetAsync("/Rep")).Content.ReadAsStringAsync();
        Assert.That(repPage, Does.Not.Contain(windowBName));
    }

    [Test]
    public async Task PostStatus_InactiveRep_IsSignedOut()
    {
        var (_, windowA, _) = await CreateOfficeWithWindowsAsync();
        var (client, userId, _) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);

        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(userId);
            user!.IsActive = false;
            Assert.That((await users.UpdateAsync(user)).Succeeded, Is.True);
        }

        var response = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Open"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
        Assert.That(await StatusesForAsync(windowA), Is.Empty);

        var repPage = await client.GetAsync("/Rep");
        Assert.That(repPage.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(repPage.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
    }

    [Test]
    public async Task PostStatus_InvalidInput_SavesNothing()
    {
        var (_, windowA, _) = await CreateOfficeWithWindowsAsync();
        var (client, userId, _) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);
        var id = windowA.ToString();

        Dictionary<string, string>[] invalid =
        [
            new() { ["ServiceWindowId"] = id },
            new() { ["ServiceWindowId"] = id, ["State"] = "7" },
            new() { ["ServiceWindowId"] = id, ["State"] = "Bogus" },
            new() { ["ServiceWindowId"] = id, ["State"] = "Open", ["Note"] = new string('a', 141) }
        ];

        foreach (var fields in invalid)
        {
            var response = await PostStatusAsync(client, token, fields);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(response.Headers.Location!.OriginalString, Does.EndWith("/Rep"));
        }
        Assert.That(await StatusesForAsync(windowA), Is.Empty);

        var blankNote = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = id,
            ["State"] = "Open",
            ["Note"] = "   "
        });
        Assert.That(blankNote.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var statusRows = await StatusesForAsync(windowA);
        Assert.That(statusRows, Has.Exactly(1).Items);
        var row = statusRows.Single();
        Assert.That(row.Note, Is.Null);
    }

    [Test]
    public async Task PostStatus_RoleLabel_IsSnapshotAtPostTime()
    {
        var (_, windowA, _) = await CreateOfficeWithWindowsAsync();
        var (client, userId, _) = await SignedInClientAsync();
        await AssignAsync(userId, windowA);
        var token = await TokenAsync(client);

        var response = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Limited"
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var window = await ctx.ServiceWindows.SingleAsync(w => w.Id == windowA);
            window.RoleLabel = "Renamed label";
            await ctx.SaveChangesAsync();
        }

        var statusRows = await StatusesForAsync(windowA);
        Assert.That(statusRows, Has.Exactly(1).Items);
        var row = statusRows.Single();
        Assert.That(row.RoleLabelSnapshot, Is.EqualTo(RoleLabel));

        var card = CardHtml(await BoardHtmlAsync(windowA), windowA);
        Assert.That(card, Does.Contain($"Official office · {RoleLabel}"));
        Assert.That(card, Does.Not.Contain("Renamed label"));
    }

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(HttpClient client, string userId, string email)> SignedInClientAsync()
    {
        var email = $"rep-{Guid.NewGuid():N}@test.local";
        string userId;
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(user, TestPassword)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, Roles.OfficeRep)).Succeeded, Is.True);
            userId = user.Id;
        }

        var client = NewClient();
        var html = await (await client.GetAsync("/Account/Login")).Content.ReadAsStringAsync();
        var login = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = TestPassword,
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login")
        }));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return (client, userId, email);
    }

    private async Task<(int officeId, int windowA, int windowB)> CreateOfficeWithWindowsAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var office = new Office
        {
            Name = $"Office {suffix}",
            Kind = OfficeKind.Registrar,
            Building = "Main",
            Latitude = 14.5979m,
            Longitude = 121.0085m,
            IsActive = true
        };
        var a = new ServiceWindow { Office = office, Name = $"Window A {suffix}", RoleLabel = RoleLabel, IsActive = true };
        var b = new ServiceWindow { Office = office, Name = $"Window B {suffix}", RoleLabel = RoleLabel, IsActive = true };
        ctx.ServiceWindows.AddRange(a, b);
        await ctx.SaveChangesAsync();
        return (office.Id, a.Id, b.Id);
    }

    private async Task AssignAsync(string userId, int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.RepWindowAssignments.Add(new RepWindowAssignment { UserId = userId, ServiceWindowId = windowId });
        await ctx.SaveChangesAsync();
    }

    private static async Task<string> TokenAsync(HttpClient client)
    {
        var html = await (await client.GetAsync("/Rep")).Content.ReadAsStringAsync();
        return AntiforgeryHelper.ExtractToken(html, "/Rep");
    }

    private static Task<HttpResponseMessage> PostStatusAsync(
        HttpClient client, string token, Dictionary<string, string> fields)
    {
        fields[AntiforgeryHelper.FieldName] = token;
        return client.PostAsync("/Rep/Status/Post", new FormUrlEncodedContent(fields));
    }

    private static async Task AssertForbiddenAsync(HttpClient client, HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.Contain("/Account/AccessDenied"));
        var denied = await client.GetAsync(response.Headers.Location);
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    private async Task<List<OfficeStatus>> StatusesForAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .OfficeStatuses.AsNoTracking().Where(s => s.ServiceWindowId == windowId).ToListAsync();
    }

    private async Task<int> TotalStatusCountAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().OfficeStatuses.CountAsync();
    }

    private async Task<string> WindowNameAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .ServiceWindows.Where(w => w.Id == windowId).Select(w => w.Name).SingleAsync();
    }

    private async Task<string> BoardHtmlAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        var officeId = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .ServiceWindows.Where(w => w.Id == windowId).Select(w => w.OfficeId).SingleAsync();
        var response = await NewClient().GetAsync($"/Board/Office/{officeId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return await response.Content.ReadAsStringAsync();
    }

    // Scope assertions to one card: the test database is shared across tests.
    private static string CardHtml(string html, int windowId)
    {
        var start = html.IndexOf($"data-window-id=\"{windowId}\"", StringComparison.Ordinal);
        Assert.That(start >= 0, Is.True, $"No board card for window {windowId}");
        var end = html.IndexOf("</article>", start, StringComparison.Ordinal);
        Assert.That(end > start, Is.True, $"Unterminated board card for window {windowId}");
        return html[start..end];
    }
}
