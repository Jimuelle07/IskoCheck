using System.Net;
using System.Net.Http;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

public class LanguageTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task SelectingTagalog_persistsCultureAndLocalReturnUrl()
    {
        using var client = db.NewClient();
        var html = await client.GetStringAsync("/Privacy?from=test");
        var token = AntiforgeryHelper.ExtractToken(html, "/Privacy");

        var response = await client.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = token,
            ["culture"] = "fil",
            ["returnUrl"] = "/Privacy?from=test"
        }));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.OriginalString, Is.EqualTo("/Privacy?from=test"));
        Assert.That((response.Headers.GetValues("Set-Cookie")).Any(cookie => cookie.StartsWith(CookieRequestCultureProvider.DefaultCookieName + "=")), Is.True);

        var page = await client.GetStringAsync("/");
        Assert.That(page, Does.Contain("<html lang=\"fil\">"));
        Assert.That(page, Does.Contain("Laktawan ang papunta sa nilalaman"));
        var privacy = await client.GetStringAsync("/Privacy");
        Assert.That(privacy, Does.Contain("Paunawa sa Privacy"));
        Assert.That(privacy, Does.Contain("Proyektong pang-estudyante ang IskoCheck"));
        var switchBack = await client.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(privacy, "/Privacy"),
            ["culture"] = "en",
            ["returnUrl"] = "/Privacy"
        }));
        Assert.That(switchBack.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var englishPrivacy = await client.GetStringAsync("/Privacy");
        Assert.That(englishPrivacy, Does.Contain("<html lang=\"en\">"));
        Assert.That(englishPrivacy, Does.Contain("Privacy Notice"));
    }

    [Test]
    public async Task CachedBoardFragments_renderInEachVisitorsLanguage()
    {
        var office = new Office
        {
            Name = $"Culture cache office {Guid.NewGuid():N}", Kind = OfficeKind.Other, Building = "Annex",
            Latitude = CampusBounds.CenterLat, Longitude = CampusBounds.CenterLng, IsActive = true
        };
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.ServiceWindows.Add(new ServiceWindow { Office = office, Name = "Culture cache window", IsActive = true, RoleLabel = "Office rep" });
            await ctx.SaveChangesAsync();
        }
        await db.ResetBoardCacheAsync();

        // Responses that set the device cookie are not cached, so each visitor makes a first request.
        using var english = db.NewClient();
        await english.GetStringAsync("/Privacy");
        Assert.That(await english.GetStringAsync("/Board/Cards"), Does.Contain("1 window"));

        using var tagalog = db.NewClient();
        var privacy = await tagalog.GetStringAsync("/Privacy");
        var switched = await tagalog.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(privacy, "/Privacy"),
            ["culture"] = "fil",
            ["returnUrl"] = "/"
        }));
        Assert.That(switched.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(await tagalog.GetStringAsync("/Board/Cards"), Does.Contain("1 na window"));
    }

    [TestCase("Admin", "/Admin/Offices", "Pamahalaan ang mga opisina sa campus")]
    [TestCase("OfficeRep", "/Rep", "I-post kung kumusta ang bawat window mo ngayon.")]
    public async Task StaffPages_followTheTagalogToggle(string role, string page, string tagalogText)
    {
        using var client = (await StaffClientAsync(role)).Client;
        await SelectCultureAsync(client, page, "fil");

        var html = await client.GetStringAsync(page);
        Assert.That(html, Does.Contain("<html lang=\"fil\">"));
        Assert.That(html, Does.Contain(tagalogText));
    }

    [Test]
    public async Task ImplicitValidationMessages_followTheTagalogToggle()
    {
        using var client = (await StaffClientAsync("Admin")).Client;
        await SelectCultureAsync(client, "/Admin/Offices/Create", "fil");

        var form = await client.GetStringAsync("/Admin/Offices/Create");
        var response = await client.PostAsync("/Admin/Offices/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(form, "/Admin/Offices/Create"),
            ["Name"] = "",
            ["Kind"] = ((int)OfficeKind.Registrar).ToString(),
            ["SortOrder"] = "1"
        }));

        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Kailangan ang Pangalan."));
    }

    [TestCase("en")]
    [TestCase("fil")]
    public async Task EveryStaffPage_rendersInEachLanguage(string culture)
    {
        using var admin = (await StaffClientAsync("Admin")).Client;
        var (rep, repId) = await StaffClientAsync("OfficeRep");
        using var repClient = rep;
        var office = new Office
        {
            Name = $"Staff pages office {Guid.NewGuid():N}", Kind = OfficeKind.Registrar, Building = "Main",
            Latitude = CampusBounds.CenterLat, Longitude = CampusBounds.CenterLng, IsActive = true
        };
        var window = new ServiceWindow { Office = office, Name = "Staff pages window", IsActive = true, RoleLabel = "Office rep" };
        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ctx.ServiceWindows.Add(window);
            await ctx.SaveChangesAsync();
            ctx.RepWindowAssignments.Add(new RepWindowAssignment { UserId = repId, ServiceWindowId = window.Id });
            await ctx.SaveChangesAsync();
        }
        await SelectCultureAsync(admin, "/Admin/Offices", culture);
        await SelectCultureAsync(rep, "/Rep", culture);

        string[] adminPages =
        [
            "/Admin/Offices", "/Admin/Offices/Create", $"/Admin/Offices/Edit/{office.Id}", $"/Admin/Offices/{office.Id}/Pin",
            "/Admin/Windows", "/Admin/Windows/Create", $"/Admin/Windows/Edit/{window.Id}",
            "/Admin/Users", "/Admin/Users/Create", $"/Admin/Users/Windows/{repId}",
            "/Admin/Status", $"/Admin/Status/{office.Id}",
            "/Admin/Suspensions", "/Admin/Suspensions/Create", "/Admin/Settings", "/Admin/Metrics"
        ];
        foreach (var page in adminPages)
            Assert.That((await admin.GetAsync(page)).StatusCode, Is.EqualTo(HttpStatusCode.OK), page);
        Assert.That(await rep.GetStringAsync("/Rep"), Does.Contain($"<html lang=\"{culture}\">"));
    }

    private async Task<(HttpClient Client, string UserId)> StaffClientAsync(string role)
    {
        string userId;
        const string password = "Test-Pass1!";
        var email = $"lang-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(user, password)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, role)).Succeeded, Is.True);
            userId = user.Id;
        }

        var client = db.NewClient();
        var loginPage = await client.GetStringAsync("/Account/Login");
        var login = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(loginPage, "/Account/Login"),
            ["Email"] = email,
            ["Password"] = password
        }));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return (client, userId);
    }

    private static async Task SelectCultureAsync(HttpClient client, string page, string culture)
    {
        var html = await client.GetStringAsync(page);
        var response = await client.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, page),
            ["culture"] = culture,
            ["returnUrl"] = page
        }));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
    }

    [Test]
    public async Task UnsupportedCulture_isRejected()
    {
        using var client = db.NewClient();
        var html = await client.GetStringAsync("/Privacy");
        var response = await client.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Privacy"),
            ["culture"] = "xx",
            ["returnUrl"] = "/Privacy"
        }));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task NonLocalReturnUrl_fallsBackToRoot()
    {
        using var client = db.NewClient();
        var html = await client.GetStringAsync("/Privacy");
        var response = await client.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Privacy"),
            ["culture"] = "en",
            ["returnUrl"] = "https://example.com/"
        }));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.OriginalString, Is.EqualTo("/"));
    }
}
