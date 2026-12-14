using System.Text.Json.Nodes;
using IskoCheck.Web.ViewModels.Board;
using IskoCheck.Web.ViewModels.Window;
using Microsoft.AspNetCore.Html;

namespace IskoCheck.Web.Services;

// schema.org JSON-LD for the public pages.
public static class StructuredData
{
    public static IHtmlContent Board(string origin, IEnumerable<(int Id, string Name)> offices)
    {
        var items = new JsonArray();
        var position = 1;
        foreach (var (id, name) in offices)
        {
            items.Add(new JsonObject
            {
                ["@type"] = "ListItem",
                ["position"] = position++,
                ["name"] = name,
                ["url"] = $"{origin}/Office/{id}"
            });
        }

        return Script(new JsonArray(
            new JsonObject
            {
                ["@type"] = "WebSite",
                ["@id"] = origin + "/#website",
                ["name"] = "IskoCheck",
                ["url"] = origin + "/",
                ["inLanguage"] = new JsonArray("en", "fil"),
                ["description"] = SeoPages.BoardDescription,
                ["about"] = University()
            },
            new JsonObject
            {
                ["@type"] = "ItemList",
                ["name"] = "PUP Sta. Mesa offices",
                ["itemListElement"] = items
            }));
    }

    public static IHtmlContent Office(string origin, OfficePageViewModel office)
    {
        var url = $"{origin}/Office/{office.Id}";
        var location = new JsonObject
        {
            ["@type"] = "Place",
            ["name"] = office.Building ?? "PUP A. Mabini Campus",
            ["address"] = Address()
        };
        if (office.Latitude is { } lat && office.Longitude is { } lng)
        {
            location["geo"] = new JsonObject
            {
                ["@type"] = "GeoCoordinates",
                ["latitude"] = (double)lat,
                ["longitude"] = (double)lng
            };
        }

        var organization = new JsonObject
        {
            ["@type"] = "Organization",
            ["name"] = office.Name,
            ["url"] = url,
            ["parentOrganization"] = University()
        };
        if (office.ContactNumber is not null) organization["telephone"] = office.ContactNumber;
        organization["location"] = location;

        return Script(new JsonArray(
            organization,
            Breadcrumbs(Crumb(1, "Status board", origin + "/"), Crumb(2, office.Name, url))));
    }

    public static IHtmlContent Window(string origin, WindowDetailsViewModel window) =>
        Script(new JsonArray(Breadcrumbs(
            Crumb(1, "Status board", origin + "/"),
            Crumb(2, window.OfficeName, $"{origin}/Office/{window.OfficeId}"),
            Crumb(3, window.WindowName, $"{origin}/Window/{window.WindowId}"))));

    // Default ToJsonString() uses JavaScriptEncoder.Default, which escapes <, > and &,
    // so admin-entered names cannot close the script element.
    private static IHtmlContent Script(JsonArray graph) => new HtmlString(
        "<script type=\"application/ld+json\">" +
        new JsonObject { ["@context"] = "https://schema.org", ["@graph"] = graph }.ToJsonString() +
        "</script>");

    private static JsonObject University() => new()
    {
        ["@type"] = "CollegeOrUniversity",
        ["name"] = "Polytechnic University of the Philippines",
        ["alternateName"] = "PUP",
        ["url"] = "https://www.pup.edu.ph/",
        ["address"] = Address()
    };

    private static JsonObject Address() => new()
    {
        ["@type"] = "PostalAddress",
        ["streetAddress"] = "A. Mabini Campus, Anonas St., Sta. Mesa",
        ["addressLocality"] = "Manila",
        ["postalCode"] = "1016",
        ["addressCountry"] = "PH"
    };

    private static JsonObject Breadcrumbs(params JsonObject[] crumbs) => new()
    {
        ["@type"] = "BreadcrumbList",
        ["itemListElement"] = new JsonArray(crumbs)
    };

    private static JsonObject Crumb(int position, string name, string url) => new()
    {
        ["@type"] = "ListItem",
        ["position"] = position,
        ["name"] = name,
        ["item"] = url
    };
}
