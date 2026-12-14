namespace IskoCheck.Web.Services;

public static class SeoPages
{
    public const string BoardDescription = "Check if PUP Sta. Mesa offices like the Registrar and Cashier are open before you go: live service-window status, student queue reports and a campus map.";
    public const string MapDescription = "Map of PUP Sta. Mesa (A. Mabini Campus) offices, with pins coloured by each office's live service-window status.";
    public const string PrivacyDescription = "What data IskoCheck collects and how it is used. IskoCheck is a student project, not an official PUP service.";

    // Indexable public pages map to their canonical path; null means the page is noindex.
    // Query strings are dropped on purpose: /?q=x and /Map?office=3 canonicalise to / and /Map.
    public static string? CanonicalPath(string? area, string? controller, string? action, object? id)
    {
        if (!string.IsNullOrEmpty(area)) return null;

        return (controller?.ToLowerInvariant(), action?.ToLowerInvariant()) switch
        {
            ("board", "index") => "/",
            ("board", "officepage") => $"/Office/{id}",
            ("map", "index") => "/Map",
            ("window", "details") => $"/Window/{id}",
            ("home", "privacy") => "/Privacy",
            _ => null
        };
    }
}
