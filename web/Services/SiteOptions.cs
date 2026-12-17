namespace IskoCheck.Web.Services;

public class SiteOptions
{
    public const string SectionName = "Site";

    // The Vercel mirror serves the same pages, so links use the canonical Render URL.
    public string PublicBaseUrl { get; set; } = "https://iskocheck.onrender.com";

    public string Origin => PublicBaseUrl.TrimEnd('/');
}
