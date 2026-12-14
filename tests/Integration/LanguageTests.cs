using System.Net;
using System.Net.Http;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class LanguageTests(DatabaseFixture db)
{
    [Fact]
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

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Privacy?from=test", response.Headers.Location?.OriginalString);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(CookieRequestCultureProvider.DefaultCookieName + "="));

        var page = await client.GetStringAsync("/");
        Assert.Contains("<html lang=\"fil\">", page);
        Assert.Contains("Laktawan ang papunta sa nilalaman", page);
        var privacy = await client.GetStringAsync("/Privacy");
        Assert.Contains("Paunawa sa Privacy", privacy);
        Assert.Contains("Proyektong pang-estudyante ang IskoCheck", privacy);
        var switchBack = await client.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(privacy, "/Privacy"),
            ["culture"] = "en",
            ["returnUrl"] = "/Privacy"
        }));
        Assert.Equal(HttpStatusCode.Redirect, switchBack.StatusCode);
        var englishPrivacy = await client.GetStringAsync("/Privacy");
        Assert.Contains("<html lang=\"en\">", englishPrivacy);
        Assert.Contains("Privacy Notice", englishPrivacy);
    }

    [Fact]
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
        Assert.Contains("1 window", await english.GetStringAsync("/Board/Cards"));

        using var tagalog = db.NewClient();
        var privacy = await tagalog.GetStringAsync("/Privacy");
        var switched = await tagalog.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(privacy, "/Privacy"),
            ["culture"] = "fil",
            ["returnUrl"] = "/"
        }));
        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Contains("1 na window", await tagalog.GetStringAsync("/Board/Cards"));
    }

    [Fact]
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

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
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

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }
}
