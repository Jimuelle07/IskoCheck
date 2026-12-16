using System.Net;
using System.Net.Http;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Localization;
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
