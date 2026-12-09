namespace IskoCheck.Web.Services.Suspensions;

using Microsoft.Extensions.Options;

/// <summary>
/// Fetches configured official sources through the named "suspensions" HttpClient and hands the raw
/// bytes to <see cref="SuspensionSourceParser"/>. Only URLs from configuration are requested.
/// Failures propagate so <c>SuspensionPollingService</c> can log them per source and continue.
/// </summary>
public class SuspensionSourceFetcher(IHttpClientFactory httpClientFactory, IOptions<SuspensionsOptions> options)
{
    public const string HttpClientName = "suspensions";

    /// <summary>Configured sources with <c>Enabled</c> true; a disabled source is never requested.</summary>
    public IEnumerable<SuspensionSourceEntry> EnabledSources => options.Value.Sources.Where(s => s.Enabled);

    public async Task<IReadOnlyList<SuspensionFeedItem>> FetchAsync(SuspensionSourceEntry source, CancellationToken ct)
    {
        if (!source.Enabled)
            throw new ArgumentException($"Suspension source '{source.Name}' is disabled.", nameof(source));

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.GetAsync(source.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new SuspensionSourceException(
                source.Name, $"HTTP {(int)response.StatusCode} from {source.Url}.", statusCode: response.StatusCode);

        // Bytes, not a string: the content type is ignored and the XML reader handles the BOM.
        var body = await response.Content.ReadAsByteArrayAsync(ct);
        return SuspensionSourceParser.Parse(source, body);
    }
}
