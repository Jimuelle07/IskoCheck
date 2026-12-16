using System.Net;
using System.Net.Http.Headers;
using System.Text;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.Extensions.Options;
using IskoCheck.Web.Services.Suspensions;

public class SuspensionSourceParserTests
{
    private static readonly SuspensionSourceEntry Pup = new()
    {
        Name = "PUP Announcements",
        SourceKind = SuspensionSource.Pup,
        Url = "https://www.pup.edu.ph/rss/announcements/?go=41",
        Format = SourceFormat.Rss
    };

    private static readonly SuspensionSourceEntry DepEd = new()
    {
        Name = "DepEd News",
        SourceKind = SuspensionSource.DepEd,
        Url = "https://www.deped.gov.ph/feed/",
        Format = SourceFormat.Rss
    };

    private static readonly SuspensionSourceEntry Pco = new()
    {
        Name = "PCO News Releases",
        SourceKind = SuspensionSource.Malacanang,
        Url = "https://pco.gov.ph/news_releases/",
        Format = SourceFormat.Html,
        ItemSelector = "article h2 a"
    };

    private static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rss", name));

    [Test]
    public async Task Fetch_PupFeedServedAsTextHtmlWithBom_IsParsedAsRss()
    {
        var body = Fixture("pup-announcements.xml");
        Assert.That(body[..3], Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
        var (fetcher, handler) = Fetcher(Pup, body, "text/html");

        var items = await fetcher.FetchAsync(Pup, CancellationToken.None);

        Assert.That(handler.Requests, Has.Exactly(1).Items);
        Assert.That(handler.Requests.Single().AbsoluteUri, Is.EqualTo(Pup.Url));
        Assert.That(items.Count, Is.EqualTo(3));
        Assert.That(items[0].Title, Is.EqualTo("Suspension of Classes and Work in PUP Sta. Mesa, Manila"));
        Assert.That(items[0].Link, Is.EqualTo("http://www.pup.edu.ph/announcements/?go=fRwdbJKyCjk%3d"));
        Assert.That(items[0].PublishedAtUtc, Is.EqualTo(new DateTime(2026, 6, 29, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(items[0].PublishedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public async Task Fetch_DepEdFeedServedAsRssXml_IsParsed()
    {
        var (fetcher, _) = Fetcher(DepEd, Fixture("deped-news.xml"), "application/rss+xml");

        var items = await fetcher.FetchAsync(DepEd, CancellationToken.None);

        Assert.That(items.Count, Is.EqualTo(2));
        Assert.That(items[0].Title, Is.EqualTo("December 4, 2026 Advisory No. 243, s. 2026 \u2013 Suspension of Classes in All Levels in Metro Manila"));
        Assert.That(items[0].Link, Does.StartWith("https://www.deped.gov.ph/2026/12/04/december-4-2026-advisory-no-243-s-2026-suspension-of-classes/?utm_source=rss&utm_medium=rss"));
        Assert.That(items[0].PublishedAtUtc, Is.EqualTo(new DateTime(2026, 12, 4, 8, 35, 10, DateTimeKind.Utc)));
    }

    [Test]
    public async Task Fetch_DisabledSource_SendsNoRequest()
    {
        var disabled = new SuspensionSourceEntry { Name = "Off", Url = "https://example.com/feed", Format = SourceFormat.Rss, Enabled = false };
        var (fetcher, handler) = Fetcher(disabled, Fixture("deped-news.xml"), "application/rss+xml", Pup, disabled);

        Assert.That(fetcher.EnabledSources, Is.EqualTo(new[] { Pup }));
        Assert.ThrowsAsync<ArgumentException>(() => fetcher.FetchAsync(disabled, CancellationToken.None));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Fetch_ErrorStatus_Throws()
    {
        var (fetcher, _) = Fetcher(Pco, [], "text/html", status: HttpStatusCode.Forbidden);

        var ex = Assert.ThrowsAsync<SuspensionSourceException>(() => fetcher.FetchAsync(Pco, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("403"));
    }

    [TestCase("")]
    [TestCase("\uFEFF  \r\n")]
    public void Parse_EmptyBody_Throws(string body)
    {
        var ex = Assert.Throws<SuspensionSourceException>(() => SuspensionSourceParser.Parse(Pup, Encoding.UTF8.GetBytes(body)));
        Assert.That(ex!.Message, Does.Contain("empty"));
    }

    [TestCase("<rss version=\"2.0\"><channel><item><title>x</title>")]   // truncated
    [TestCase("<html><body>Forbidden</body></html>")]                    // not a feed
    public void Parse_MalformedFeed_Throws(string body)
    {
        Assert.Throws<SuspensionSourceException>(() => SuspensionSourceParser.Parse(Pup, Encoding.UTF8.GetBytes(body)));
    }

    [Test]
    public void Parse_RssItemWithoutUsableLinkOrDate_IsSkipped()
    {
        const string feed = """
            <rss version="2.0"><channel><title>t</title><link>https://www.pup.edu.ph/</link><description>d</description>
            <item><title>Good</title><link>/announcements/?go=1</link><pubDate>Mon, 29 Jun 2026 00:00:00 GMT</pubDate></item>
            <item><title>No link</title><pubDate>Mon, 29 Jun 2026 00:00:00 GMT</pubDate></item>
            <item><title>Script link</title><link>javascript:alert(1)</link><pubDate>Mon, 29 Jun 2026 00:00:00 GMT</pubDate></item>
            <item><title>Bad date</title><link>https://www.pup.edu.ph/a</link><pubDate>someday</pubDate></item>
            </channel></rss>
            """;

        var items = SuspensionSourceParser.Parse(Pup, Encoding.UTF8.GetBytes(feed));
        Assert.That(items, Has.Exactly(1).Items);
        var item = items.Single();

        Assert.That(item.Title, Is.EqualTo("Good"));
        Assert.That(item.Link, Is.EqualTo("https://www.pup.edu.ph/announcements/?go=1"));
    }

    [Test]
    public void Parse_Html_UsesSelectorAndResolvesRelativeLinks()
    {
        const string html = """
            <html><body>
              <nav><h2><a href="/ignored">Menu</a></h2></nav>
              <article><h2><a href="/news_releases/walang-pasok/">Walang pasok sa <b>Metro Manila</b></a></h2>
                <time datetime="2026-12-04T06:30:00+08:00">December 4, 2026</time></article>
              <article><h2><a href="/news_releases/undated/">Undated release</a></h2></article>
              <article><h2><a href="https://pco.gov.ph/news_releases/other/">Other release</a></h2>
                <span class="meta"><time>December 3, 2026</time></span></article>
              <script>document.body.innerHTML = '<article><h2><a href="/injected">Injected</a></h2></article>';</script>
            </body></html>
            """;

        var items = SuspensionSourceParser.Parse(Pco, Encoding.UTF8.GetBytes(html));

        Assert.That(items.Count, Is.EqualTo(2));
        Assert.That(items[0].Title, Is.EqualTo("Walang pasok sa Metro Manila"));
        Assert.That(items[0].Link, Is.EqualTo("https://pco.gov.ph/news_releases/walang-pasok/"));
        Assert.That(items[0].PublishedAtUtc, Is.EqualTo(new DateTime(2026, 12, 3, 22, 30, 0, DateTimeKind.Utc)));
        Assert.That(items[1].Link, Is.EqualTo("https://pco.gov.ph/news_releases/other/"));
        Assert.That(items[1].PublishedAtUtc, Is.EqualTo(new DateTime(2026, 12, 2, 16, 0, 0, DateTimeKind.Utc)));   // bare date = Manila midnight
    }

    [Test]
    public void Parse_HtmlSelectorMatchesNothing_Throws()
    {
        var ex = Assert.Throws<SuspensionSourceException>(() =>
            SuspensionSourceParser.Parse(Pco, Encoding.UTF8.GetBytes("<html><body><p>Access denied</p></body></html>")));
        Assert.That(ex!.Message, Does.Contain("article h2 a"));
    }

    private static (SuspensionSourceFetcher, StubHandler) Fetcher(
        SuspensionSourceEntry source, byte[] body, string contentType,
        params SuspensionSourceEntry[] configured) =>
        Fetcher(source, body, contentType, HttpStatusCode.OK, configured);

    private static (SuspensionSourceFetcher, StubHandler) Fetcher(
        SuspensionSourceEntry source, byte[] body, string contentType, HttpStatusCode status,
        params SuspensionSourceEntry[] configured)
    {
        var handler = new StubHandler(body, contentType, status);
        var options = Options.Create(new SuspensionsOptions { Sources = configured.Length > 0 ? [.. configured] : [source] });
        return (new SuspensionSourceFetcher(new StubFactory(handler), options), handler);
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.That(name, Is.EqualTo(SuspensionSourceFetcher.HttpClientName));
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private sealed class StubHandler(byte[] body, string contentType, HttpStatusCode status) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }
    }
}
