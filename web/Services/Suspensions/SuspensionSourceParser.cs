namespace IskoCheck.Web.Services.Suspensions;

using System.Globalization;
using System.ServiceModel.Syndication;
using System.Xml;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

/// <summary>One neutral item from an official source, ready for <see cref="SuspensionClassifier"/>.</summary>
public sealed record SuspensionFeedItem(string Title, string Link, DateTime PublishedAtUtc);

/// <summary>A source response that could not be turned into items (empty, malformed, or no usable items).</summary>
public sealed class SuspensionSourceException(
    string sourceName, string message, Exception? inner = null, System.Net.HttpStatusCode? statusCode = null)
    : Exception($"Suspension source '{sourceName}': {message}", inner)
{
    public string SourceName { get; } = sourceName;

    /// <summary>The HTTP status when the source answered with an error; null for parse failures.</summary>
    public System.Net.HttpStatusCode? StatusCode { get; } = statusCode;
}

/// <summary>
/// Turns a raw source response into <see cref="SuspensionFeedItem"/>s. The parser is chosen by the
/// configured <see cref="SourceFormat"/>, never by the response content type (the PUP feed is RSS
/// served as text/html with a UTF-8 BOM). It never decides whether an item is a suspension, never
/// renders HTML and never runs script from a response.
/// </summary>
public static class SuspensionSourceParser
{
    /// <summary>Manila is UTC+8 with no DST (D7); used for HTML dates that carry no offset.</summary>
    private static readonly TimeSpan ManilaOffset = TimeSpan.FromHours(8);

    public static IReadOnlyList<SuspensionFeedItem> Parse(SuspensionSourceEntry source, byte[] body)
    {
        if (IsBlank(body))
            throw new SuspensionSourceException(source.Name, "the response body is empty.");

        var baseUri = new Uri(source.Url, UriKind.Absolute);
        return source.Format switch
        {
            SourceFormat.Rss => ParseRss(source, baseUri, body),
            SourceFormat.Html => ParseHtml(source, baseUri, body),
            _ => throw new SuspensionSourceException(source.Name, $"unsupported format '{source.Format}'.")
        };
    }

    private static List<SuspensionFeedItem> ParseRss(SuspensionSourceEntry source, Uri baseUri, byte[] body)
    {
        SyndicationFeed feed;
        try
        {
            // Bytes go straight to the XML reader, which honours the BOM and the XML declaration.
            using var stream = new MemoryStream(body, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            });
            var formatter = new Rss20FeedFormatter { DateTimeParser = TryParseFeedDate };
            if (formatter.CanRead(reader))
            {
                formatter.ReadFrom(reader);
                feed = formatter.Feed;
            }
            else
            {
                var atom = new Atom10FeedFormatter { DateTimeParser = TryParseFeedDate };
                if (!atom.CanRead(reader))
                    throw new SuspensionSourceException(source.Name, "the response is not an RSS or Atom feed.");
                atom.ReadFrom(reader);
                feed = atom.Feed;
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            throw new SuspensionSourceException(source.Name, $"the feed is malformed ({ex.Message})", ex);
        }

        var raw = feed.Items.ToList();
        var items = new List<SuspensionFeedItem>(raw.Count);
        foreach (var item in raw)
        {
            var title = item.Title?.Text?.Trim();
            var link = item.Links.FirstOrDefault(l => l.RelationshipType is null or "alternate")?.Uri
                       ?? item.Links.FirstOrDefault()?.Uri;
            var published = item.PublishDate != default ? item.PublishDate : item.LastUpdatedTime;

            if (ToItem(title, link?.OriginalString, published, baseUri) is { } parsed)
                items.Add(parsed);
        }

        if (raw.Count > 0 && items.Count == 0)
            throw new SuspensionSourceException(source.Name, "no item had a title, an absolute link and a publish date.");
        return items;
    }

    private static List<SuspensionFeedItem> ParseHtml(SuspensionSourceEntry source, Uri baseUri, byte[] body)
    {
        if (string.IsNullOrWhiteSpace(source.ItemSelector))
            throw new SuspensionSourceException(source.Name, "an Html source needs an ItemSelector.");

        // HtmlParser only builds a DOM: no browsing context, no scripting, nothing is rendered.
        using var stream = new MemoryStream(body, writable: false);
        using var document = new HtmlParser().ParseDocument(stream);

        IHtmlCollection<IElement> matches;
        try
        {
            matches = document.QuerySelectorAll(source.ItemSelector);
        }
        catch (DomException ex)
        {
            throw new SuspensionSourceException(source.Name, $"invalid ItemSelector '{source.ItemSelector}'.", ex);
        }

        if (matches.Length == 0)
            throw new SuspensionSourceException(source.Name, $"no element matched ItemSelector '{source.ItemSelector}'.");

        var items = new List<SuspensionFeedItem>(matches.Length);
        foreach (var match in matches)
        {
            var anchor = match.LocalName == "a" ? match : match.QuerySelector("a[href]");
            var title = match.TextContent.Trim();
            if (ToItem(title, anchor?.GetAttribute("href"), NearestDate(match, matches), baseUri) is { } parsed)
                items.Add(parsed);
        }

        if (items.Count == 0)
            throw new SuspensionSourceException(source.Name, "no matched item had a title, an absolute link and a publish date.");
        return items;
    }

    private static SuspensionFeedItem? ToItem(string? title, string? href, DateTimeOffset published, Uri baseUri)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(href) || published == default)
            return null;
        if (!Uri.TryCreate(baseUri, href.Trim(), out var absolute)
            || (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps))
            return null;
        return new SuspensionFeedItem(title, absolute.AbsoluteUri, published.UtcDateTime);
    }

    // The closest <time> to the matched element: inside it first, then inside each ancestor, stopping
    // before an ancestor that also holds another matched item (its dates belong to that item).
    private static DateTimeOffset NearestDate(IElement match, IHtmlCollection<IElement> matches)
    {
        for (var scope = match; scope is not null; scope = scope.ParentElement)
        {
            if (scope != match && matches.Any(other => other != match && scope.Contains(other)))
                break;
            foreach (var time in scope.QuerySelectorAll("time"))
            {
                var text = time.GetAttribute("datetime") ?? time.TextContent;
                if (TryParseLooseDate(text, out var value))
                    return value;
            }
        }
        return default;
    }

    private static bool TryParseLooseDate(string? text, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)
            || !DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal, out var parsed))
            return false;
        // A date with its own offset comes back as UTC; a bare date or time is Manila wall-clock time.
        value = parsed.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(parsed, TimeSpan.Zero)
            : new DateTimeOffset(parsed, ManilaOffset);
        return true;
    }

    // A bad date on one item leaves it undated (and skipped) instead of failing the whole feed.
    private static bool TryParseFeedDate(XmlDateTimeData data, out DateTimeOffset value)
    {
        if (DateTimeOffset.TryParse(data.DateTimeString, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out value))
            return true;
        value = default;
        return true;
    }

    private static bool IsBlank(byte[] body)
    {
        var start = body.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        foreach (var b in body.AsSpan(start))
            if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
                return false;
        return true;
    }
}
