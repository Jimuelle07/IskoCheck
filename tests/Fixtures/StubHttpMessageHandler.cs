using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;

public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    public const string PupUrl = "https://www.pup.edu.ph/rss/announcements/?go=41";
    public const string DepEdUrl = "https://www.deped.gov.ph/feed/";
    public const string PcoUrl = "https://pco.gov.ph/news_releases/";

    public ConcurrentQueue<Uri> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI is null.");
        Requests.Enqueue(uri);

        return uri.AbsoluteUri switch
        {
            PupUrl => await FixtureResponseAsync("pup-announcements.xml", "text/html", ct),
            DepEdUrl => await FixtureResponseAsync("deped-news.xml", "application/rss+xml", ct),
            PcoUrl => new HttpResponseMessage(HttpStatusCode.Forbidden),
            _ => throw new InvalidOperationException($"Unexpected HTTP request to {uri}")
        };
    }

    private static async Task<HttpResponseMessage> FixtureResponseAsync(
        string fileName, string mediaType, CancellationToken ct)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rss", fileName);
        var body = await File.ReadAllBytesAsync(path, ct);
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType) { CharSet = "utf-8" };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }
}
