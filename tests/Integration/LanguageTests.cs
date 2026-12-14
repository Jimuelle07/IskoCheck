using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Localization;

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
