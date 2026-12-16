using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Board;
using Microsoft.AspNetCore.Http;

public class SeoUnitTests
{
    [TestCase("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", true)]
    [TestCase("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; GPTBot/1.1; +https://openai.com/gptbot)", true)]
    [TestCase("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; ClaudeBot/1.0; +claudebot@anthropic.com)", true)]
    [TestCase("facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)", true)]
    [TestCase("Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)", true)]
    [TestCase("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36", false)]
    [TestCase("Mozilla/5.0 (Linux; Android 10; CUBOT_X30) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36", false)]
    [TestCase("", false)]
    public void CrawlerDetector_MatchesCrawlersOnly(string userAgent, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.UserAgent = userAgent;

        Assert.That(CrawlerDetector.IsCrawler(context.Request), Is.EqualTo(expected));
    }

    [Test]
    public void StructuredDataBoard_PublishesOrganizationLogo()
    {
        var html = StructuredData.Board("https://iskocheck.onrender.com", false, []).ToString()!;

        Assert.That(html, Does.Contain("https://iskocheck.onrender.com/img/favicon-192.png"));
        Assert.That(html, Does.Contain("\"publisher\":{\"@id\":\"https://iskocheck.onrender.com/#organization\"}"));
    }

    [Test]
    public void StructuredDataOffice_EscapesScriptClosingTags()
    {
        var html = StructuredData.Office("https://iskocheck.onrender.com", tagalog: false, "Status board", new OfficePageViewModel
        {
            Id = 1,
            Name = "</script><script>alert(1)</script>",
            Kind = OfficeKind.Other
        }).ToString()!;

        Assert.That(html, Does.Contain("\\u003C/script\\u003E"));
        Assert.That(html.Split("</script>").Length - 1, Is.EqualTo(1));
    }

    [TestCase(null, "Board", "Index", null, "/")]
    [TestCase(null, "board", "officepage", "5", "/Office/5")]
    [TestCase("Admin", "Status", "Index", null, null)]
    [TestCase(null, "Account", "Login", null, null)]
    public void CanonicalPath_MapsPublicPagesAndSkipsPrivateOnes(string? area, string controller, string action, string? id, string? expected)
    {
        Assert.That(SeoPages.CanonicalPath(area, controller, action, id), Is.EqualTo(expected));
    }
}
