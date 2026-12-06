using Microsoft.AspNetCore.Mvc.Testing;

[Collection("Integration")]
public class ResponseHeadersTests(DatabaseFixture db)
{
    [Fact]
    public async Task Static_assets_are_cached_and_html_is_compressed_without_compressing_the_hub()
    {
        using var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var asset = await client.GetAsync("/css/site.css?v=headers-test");
        asset.EnsureSuccessStatusCode();
        var cache = Assert.IsType<System.Net.Http.Headers.CacheControlHeaderValue>(asset.Headers.CacheControl);
        Assert.True(cache.Public);
        Assert.Equal(TimeSpan.FromDays(365), cache.MaxAge);
        Assert.Contains(cache.Extensions, directive => directive.Name == "immutable");

        using var unversionedAsset = await client.GetAsync("/css/site.css");
        unversionedAsset.EnsureSuccessStatusCode();
        var unversionedCache = Assert.IsType<System.Net.Http.Headers.CacheControlHeaderValue>(unversionedAsset.Headers.CacheControl);
        Assert.True(unversionedCache.Public);
        Assert.Equal(TimeSpan.FromDays(7), unversionedCache.MaxAge);
        Assert.DoesNotContain(unversionedCache.Extensions, directive => directive.Name == "immutable");

        client.DefaultRequestHeaders.AcceptEncoding.ParseAdd("br, gzip");
        using var page = await client.GetAsync("/");
        page.EnsureSuccessStatusCode();
        Assert.Contains(page.Content.Headers.ContentEncoding, encoding => encoding is "br" or "gzip");

        using var hub = await client.PostAsync("/hubs/status/negotiate?negotiateVersion=1", null);
        hub.EnsureSuccessStatusCode();
        Assert.Empty(hub.Content.Headers.ContentEncoding);
    }
}
