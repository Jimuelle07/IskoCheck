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

    [Fact]
    public async Task Fetch_PupFeedServedAsTextHtmlWithBom_IsParsedAsRss()
    {
        var body = Fixture("pup-announcements.xml");
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, body[..3]);
        var (fetcher, handler) = Fetcher(Pup, body, "text/html");

        var items = await fetcher.FetchAsync(Pup, CancellationToken.None);

        Assert.Equal(Pup.Url, Assert.Single(handler.Requests).AbsoluteUri);
        Assert.Equal(3, items.Count);
        Assert.Equal("Suspension of Classes and Work in PUP Sta. Mesa, Manila", items[0].Title);
        Assert.Equal("http://www.pup.edu.ph/announcements/?go=fRwdbJKyCjk%3d", items[0].Link);
        Assert.Equal(new DateTime(2026, 6, 29, 0, 0, 0, DateTimeKind.Utc), items[0].PublishedAtUtc);
        Assert.Equal(DateTimeKind.Utc, items[0].PublishedAtUtc.Kind);
    }

    [Fact]
    public async Task Fetch_DepEdFeedServedAsRssXml_IsParsed()
    {
        var (fetcher, _) = Fetcher(DepEd, Fixture("deped-news.xml"), "application/rss+xml");

        var items = await fetcher.FetchAsync(DepEd, CancellationToken.None);

        Assert.Equal(2, items.Count);
        Assert.Equal("December 4, 2026 Advisory No. 243, s. 2026 \u2013 Suspension of Classes in All Levels in Metro Manila", items[0].Title);
        Assert.StartsWith("https://www.deped.gov.ph/2026/12/04/december-4-2026-advisory-no-243-s-2026-suspension-of-classes/?utm_source=rss&utm_medium=rss", items[0].Link);
        Assert.Equal(new DateTime(2026, 12, 4, 8, 35, 10, DateTimeKind.Utc), items[0].PublishedAtUtc);
    }

    [Fact]
    public async Task Fetch_DisabledSource_SendsNoRequest()
    {
        var disabled = new SuspensionSourceEntry { Name = "Off", Url = "https://example.com/feed", Format = SourceFormat.Rss, Enabled = false };
        var (fetcher, handler) = Fetcher(disabled, Fixture("deped-news.xml"), "application/rss+xml", Pup, disabled);

        Assert.Equal(new[] { Pup }, fetcher.EnabledSources);
        await Assert.ThrowsAsync<ArgumentException>(() => fetcher.FetchAsync(disabled, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Fetch_ErrorStatus_Throws()
    {
        var (fetcher, _) = Fetcher(Pco, [], "text/html", status: HttpStatusCode.Forbidden);

        var ex = await Assert.ThrowsAsync<SuspensionSourceException>(() => fetcher.FetchAsync(Pco, CancellationToken.None));
        Assert.Contains("403", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\uFEFF  \r\n")]
    public void Parse_EmptyBody_Throws(string body)
    {
        var ex = Assert.Throws<SuspensionSourceException>(() => SuspensionSourceParser.Parse(Pup, Encoding.UTF8.GetBytes(body)));
        Assert.Contains("empty", ex.Message);
    }

    [Theory]
    [InlineData("<rss version=\"2.0\"><channel><item><title>x</title>")]   // truncated
    [InlineData("<html><body>Forbidden</body></html>")]                    // not a feed
    public void Parse_MalformedFeed_Throws(string body)
    {
        Assert.Throws<SuspensionSourceException>(() => SuspensionSourceParser.Parse(Pup, Encoding.UTF8.GetBytes(body)));
    }

    [Fact]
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

        var item = Assert.Single(SuspensionSourceParser.Parse(Pup, Encoding.UTF8.GetBytes(feed)));

        Assert.Equal("Good", item.Title);
        Assert.Equal("https://www.pup.edu.ph/announcements/?go=1", item.Link);
    }

    [Fact]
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

        Assert.Equal(2, items.Count);
        Assert.Equal("Walang pasok sa Metro Manila", items[0].Title);
        Assert.Equal("https://pco.gov.ph/news_releases/walang-pasok/", items[0].Link);
        Assert.Equal(new DateTime(2026, 12, 3, 22, 30, 0, DateTimeKind.Utc), items[0].PublishedAtUtc);
        Assert.Equal("https://pco.gov.ph/news_releases/other/", items[1].Link);
        Assert.Equal(new DateTime(2026, 12, 2, 16, 0, 0, DateTimeKind.Utc), items[1].PublishedAtUtc);   // bare date = Manila midnight
    }

    [Fact]
    public void Parse_HtmlSelectorMatchesNothing_Throws()
    {
        var ex = Assert.Throws<SuspensionSourceException>(() =>
            SuspensionSourceParser.Parse(Pco, Encoding.UTF8.GetBytes("<html><body><p>Access denied</p></body></html>")));
        Assert.Contains("article h2 a", ex.Message);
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
            Assert.Equal(SuspensionSourceFetcher.HttpClientName, name);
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
