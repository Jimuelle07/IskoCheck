using System.Text.RegularExpressions;

namespace IskoCheck.Web.Services;

// Keeps search and AI crawlers out of the usage metrics.
public static partial class CrawlerDetector
{
    public static bool IsCrawler(HttpRequest request) => CrawlerAgent().IsMatch(request.Headers.UserAgent.ToString());

    // \b keeps phone models such as CUBOT_X30 from matching "bot".
    [GeneratedRegex(@"(?:bot|crawler|spider|slurp)\b|facebookexternalhit|meta-externalagent|chatgpt-user|perplexity-user|claude-user|google-inspectiontool", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CrawlerAgent();
}
