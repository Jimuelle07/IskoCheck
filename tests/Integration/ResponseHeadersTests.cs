using IskoCheck.Web.Middleware;
using Microsoft.AspNetCore.Mvc.Testing;

public class ResponseHeadersTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Pages_static_files_and_error_pages_send_security_headers()
    {
        using var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        foreach (var path in new[] { "/", "/css/site.css", "/Window/2147483647" })
        {
            using var response = await client.GetAsync(path);
            Assert.That(response.Headers.GetValues("X-Content-Type-Options").Single(), Is.EqualTo("nosniff"));
            Assert.That(response.Headers.GetValues("X-Frame-Options").Single(), Is.EqualTo("DENY"));
            Assert.That(response.Headers.GetValues("Referrer-Policy").Single(), Is.EqualTo("strict-origin-when-cross-origin"));
            Assert.That(response.Headers.GetValues("Content-Security-Policy").Single(), Is.EqualTo(SecurityHeadersMiddleware.ContentSecurityPolicy));
        }
    }

    [Test]
    public async Task Static_assets_are_cached_and_html_is_compressed_without_compressing_the_hub()
    {
        using var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var asset = await client.GetAsync("/css/site.css?v=headers-test");
        asset.EnsureSuccessStatusCode();
        Assert.That(asset.Headers.CacheControl, Is.TypeOf<System.Net.Http.Headers.CacheControlHeaderValue>());
        var cache = (System.Net.Http.Headers.CacheControlHeaderValue)asset.Headers.CacheControl!;
        Assert.That(cache.Public, Is.True);
        Assert.That(cache.MaxAge, Is.EqualTo(TimeSpan.FromDays(365)));
        Assert.That(cache.Extensions.Any(directive => directive.Name == "immutable"), Is.True);

        using var unversionedAsset = await client.GetAsync("/css/site.css");
        unversionedAsset.EnsureSuccessStatusCode();
        Assert.That(unversionedAsset.Headers.CacheControl, Is.TypeOf<System.Net.Http.Headers.CacheControlHeaderValue>());
        var unversionedCache = (System.Net.Http.Headers.CacheControlHeaderValue)unversionedAsset.Headers.CacheControl!;
        Assert.That(unversionedCache.Public, Is.True);
        Assert.That(unversionedCache.MaxAge, Is.EqualTo(TimeSpan.FromDays(7)));
        Assert.That(unversionedCache.Extensions.Any(directive => directive.Name == "immutable"), Is.False);

        client.DefaultRequestHeaders.AcceptEncoding.ParseAdd("br, gzip");
        using var page = await client.GetAsync("/");
        page.EnsureSuccessStatusCode();
        Assert.That(page.Content.Headers.ContentEncoding.Any(encoding => encoding is "br" or "gzip"), Is.True);

        using var hub = await client.PostAsync("/hubs/status/negotiate?negotiateVersion=1", null);
        hub.EnsureSuccessStatusCode();
        Assert.That(hub.Content.Headers.ContentEncoding, Is.Empty);
    }
}
