using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class PostStatusTests(DatabaseFixture db)
{
    private const string TestPassword = "Test-Pass1!";
    private const string RoleLabel = "Registrar window rep";

    [Fact]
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

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/Rep", response.Headers.Location!.OriginalString);

        var row = Assert.Single(await StatusesForAsync(windowA));
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        Assert.Equal(WindowState.Open, row.State);
        Assert.Equal(clock.Today(), row.ServiceDate);
        Assert.Equal(time.GetUtcNow().UtcDateTime, row.PostedAtUtc);
        Assert.Equal(userId, row.PostedByUserId);
        Assert.Equal(RoleLabel, row.RoleLabelSnapshot);
        Assert.Null(row.Note);
        Assert.False(row.CutoffReached);

        var board = await BoardHtmlAsync(windowA);
        var card = CardHtml(board, windowA);
        Assert.Contains("Open", card);
        Assert.Contains($"Official office · {RoleLabel}", card);
        Assert.DoesNotContain(email, board);
        Assert.DoesNotContain(userId, board);

        var repPage = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains("Status posted for", repPage);
    }

    [Fact]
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
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        var html = await client.GetStringAsync("/Rep");
        Assert.Matches($@"<input(?=[^>]*id=""window-{windowA}-state-open"")(?=[^>]*checked=""checked"")[^>]*>", html);
        Assert.Contains("value=\"Returns ready after lunch\"", html);
        Assert.Matches($@"<input(?=[^>]*id=""window-{windowA}-cutoff"")(?=[^>]*checked=""checked"")[^>]*>", html);
        Assert.Contains("Current: Open · posted", html);
    }

    [Fact]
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
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

        var row = Assert.Single(await StatusesForAsync(windowA));
        Assert.Equal("System down, back at 2 PM", row.Note);
        Assert.True(row.CutoffReached);

        var card = CardHtml(await BoardHtmlAsync(windowA), windowA);
        Assert.Contains("System down, back at 2 PM", card);
        Assert.Contains("Queue cut-off reached", card);

        var second = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Closed",
            ["Note"] = "<b>x</b>"
        });
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal(2, (await StatusesForAsync(windowA)).Count);

        card = CardHtml(await BoardHtmlAsync(windowA), windowA);
        Assert.Contains("Closed", card);
        Assert.DoesNotContain("Queue cut-off reached", card);
        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", card);
        Assert.DoesNotContain("<b>x</b>", card);
    }

    [Fact]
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
        Assert.Equal(countBefore, await TotalStatusCountAsync());
        Assert.Empty(await StatusesForAsync(windowB));

        var windowBName = await WindowNameAsync(windowB);
        var repPage = await (await client.GetAsync("/Rep")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(windowBName, repPage);
    }

    [Fact]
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
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        }

        var response = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = windowA.ToString(),
            ["State"] = "Open"
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
        Assert.Empty(await StatusesForAsync(windowA));

        var repPage = await client.GetAsync("/Rep");
        Assert.Equal(HttpStatusCode.Redirect, repPage.StatusCode);
        Assert.Contains("/Account/Login", repPage.Headers.Location!.ToString());
    }

    [Fact]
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
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.EndsWith("/Rep", response.Headers.Location!.OriginalString);
        }
        Assert.Empty(await StatusesForAsync(windowA));

        var blankNote = await PostStatusAsync(client, token, new()
        {
            ["ServiceWindowId"] = id,
            ["State"] = "Open",
            ["Note"] = "   "
        });
        Assert.Equal(HttpStatusCode.Redirect, blankNote.StatusCode);
        var row = Assert.Single(await StatusesForAsync(windowA));
        Assert.Null(row.Note);
    }

    [Fact]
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
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var window = await ctx.ServiceWindows.SingleAsync(w => w.Id == windowA);
            window.RoleLabel = "Renamed label";
            await ctx.SaveChangesAsync();
        }

        var row = Assert.Single(await StatusesForAsync(windowA));
        Assert.Equal(RoleLabel, row.RoleLabelSnapshot);

        var card = CardHtml(await BoardHtmlAsync(windowA), windowA);
        Assert.Contains($"Official office · {RoleLabel}", card);
        Assert.DoesNotContain("Renamed label", card);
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
            Assert.True((await users.CreateAsync(user, TestPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Roles.OfficeRep)).Succeeded);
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
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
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
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
        var denied = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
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
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    // Scope assertions to one card: the test database is shared across tests.
    private static string CardHtml(string html, int windowId)
    {
        var start = html.IndexOf($"data-window-id=\"{windowId}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No board card for window {windowId}");
        var end = html.IndexOf("</article>", start, StringComparison.Ordinal);
        Assert.True(end > start, $"Unterminated board card for window {windowId}");
        return html[start..end];
    }
}
