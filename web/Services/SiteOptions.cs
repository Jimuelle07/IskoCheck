namespace IskoCheck.Web.Services;

public class SiteOptions
{
    public const string SectionName = "Site";

    // Canonical public host (D16 in docs/deployment.md); the Vercel mirror serves the same pages.
    public string PublicBaseUrl { get; set; } = "https://iskocheck.onrender.com";

    public string Origin => PublicBaseUrl.TrimEnd('/');
}
