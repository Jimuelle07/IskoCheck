using System.Text.RegularExpressions;

namespace IskoCheck.Web.Services;

// Crawlers carry no culture cookie, so the Tagalog version of each indexable page also lives under
// /tl. The prefix is stripped before routing and the request is rendered in Tagalog.
public static partial class TagalogUrls
{
    public const string Prefix = "/tl";
    private const string ItemKey = "IskoCheck.TagalogUrl";

    public static bool IsTagalogUrl(HttpContext context) => context.Items.ContainsKey(ItemKey);

    // Canonical English path to its Tagalog URL path: "/" -> "/tl", "/Map" -> "/tl/Map".
    public static string PathFor(string canonicalPath) => canonicalPath == "/" ? Prefix : Prefix + canonicalPath;

    public static Task Rewrite(HttpContext context, RequestDelegate next)
    {
        var match = IndexablePage().Match(context.Request.Path.Value ?? "");
        if (match.Success)
        {
            context.Items[ItemKey] = true;
            context.Request.Path = match.Groups["page"].Success ? match.Groups["page"].Value : "/";
            // Live fragments and later clicks to unprefixed pages follow the cookie, so keep them in Tagalog.
            if (context.Request.Cookies[CultureCookie.Name] != CultureCookie.ValueFor("fil"))
                CultureCookie.Append(context, "fil");
        }
        return next(context);
    }

    // Only the pages SeoPages.CanonicalPath marks indexable; anything else under /tl is a 404.
    [GeneratedRegex("^/tl(?<page>/|/Map|/Privacy|/Office/[0-9]+|/Window/[0-9]+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IndexablePage();
}
