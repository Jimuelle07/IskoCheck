using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Board;
using Microsoft.AspNetCore.Http;

public class SeoUnitTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", true)]
    [InlineData("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; GPTBot/1.1; +https://openai.com/gptbot)", true)]
    [InlineData("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; ClaudeBot/1.0; +claudebot@anthropic.com)", true)]
    [InlineData("facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)", true)]
    [InlineData("Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)", true)]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36", false)]
    [InlineData("Mozilla/5.0 (Linux; Android 10; CUBOT_X30) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36", false)]
    [InlineData("", false)]
    public void CrawlerDetector_MatchesCrawlersOnly(string userAgent, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.UserAgent = userAgent;

        Assert.Equal(expected, CrawlerDetector.IsCrawler(context.Request));
    }

    [Fact]
    public void StructuredDataBoard_PublishesOrganizationLogo()
    {
        var html = StructuredData.Board("https://iskocheck.onrender.com", false, []).ToString()!;

        Assert.Contains("https://iskocheck.onrender.com/img/favicon-192.png", html);
        Assert.Contains("\"publisher\":{\"@id\":\"https://iskocheck.onrender.com/#organization\"}", html);
    }

    [Fact]
    public void StructuredDataOffice_EscapesScriptClosingTags()
    {
        var html = StructuredData.Office("https://iskocheck.onrender.com", tagalog: false, "Status board", new OfficePageViewModel
        {
            Id = 1,
            Name = "</script><script>alert(1)</script>",
            Kind = OfficeKind.Other
        }).ToString()!;

        Assert.Contains("\\u003C/script\\u003E", html);
        Assert.Equal(1, html.Split("</script>").Length - 1);
    }

    [Theory]
    [InlineData(null, "Board", "Index", null, "/")]
    [InlineData(null, "board", "officepage", "5", "/Office/5")]
    [InlineData("Admin", "Status", "Index", null, null)]
    [InlineData(null, "Account", "Login", null, null)]
    public void CanonicalPath_MapsPublicPagesAndSkipsPrivateOnes(string? area, string controller, string action, string? id, string? expected)
    {
        Assert.Equal(expected, SeoPages.CanonicalPath(area, controller, action, id));
    }
}
