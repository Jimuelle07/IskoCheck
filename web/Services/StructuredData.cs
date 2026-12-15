using System.Text.Json.Nodes;
using IskoCheck.Web.ViewModels.Board;
using IskoCheck.Web.ViewModels.Window;
using Microsoft.AspNetCore.Html;

namespace IskoCheck.Web.Services;

// schema.org JSON-LD for the public pages.
public static class StructuredData
{
    // tagalog: the page is served under /tl, so its own links point at the /tl versions.
    public static IHtmlContent Board(string origin, bool tagalog, IEnumerable<(int Id, string Name)> offices)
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
                ["url"] = PageUrl(origin, tagalog, $"/Office/{id}")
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
                ["about"] = University(),
                ["creator"] = new JsonObject { ["@id"] = TeamId(origin) },
                ["publisher"] = new JsonObject { ["@id"] = origin + "/#organization" }
            },
            new JsonObject
            {
                ["@type"] = "Organization",
                ["@id"] = origin + "/#organization",
                ["name"] = "IskoCheck",
                ["url"] = origin + "/",
                ["logo"] = new JsonObject
                {
                    ["@type"] = "ImageObject",
                    ["url"] = origin + "/img/favicon-192.png",
                    ["width"] = 192,
                    ["height"] = 192
                }
            },
            new JsonObject
            {
                ["@type"] = "ItemList",
                ["name"] = "PUP Sta. Mesa offices",
                ["itemListElement"] = items
            }));
    }

    public static IHtmlContent Office(string origin, bool tagalog, string boardName, OfficePageViewModel office)
    {
        var url = PageUrl(origin, tagalog, $"/Office/{office.Id}");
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
            Breadcrumbs(Crumb(1, boardName, PageUrl(origin, tagalog, "/")), Crumb(2, office.Name, url))));
    }

    public static IHtmlContent Window(string origin, bool tagalog, string boardName, WindowDetailsViewModel window) =>
        Script(new JsonArray(Breadcrumbs(
            Crumb(1, boardName, PageUrl(origin, tagalog, "/")),
            Crumb(2, window.OfficeName, PageUrl(origin, tagalog, $"/Office/{window.OfficeId}")),
            Crumb(3, window.WindowName, PageUrl(origin, tagalog, $"/Window/{window.WindowId}")))));

    // The student team behind IskoCheck, so searches for the project or its members find the privacy page.
    public static IHtmlContent Privacy(string origin, bool tagalog)
    {
        var members = new JsonArray();
        foreach (var member in ProjectTeam.Members)
        {
            members.Add(new JsonObject
            {
                ["@type"] = "Person",
                ["name"] = member.Name,
                ["jobTitle"] = member.Role,
                ["image"] = $"{origin}/img/team/{member.Photo}.webp",
                ["sameAs"] = new JsonArray(member.LinkedIn, $"https://github.com/{member.GitHub}"),
                ["affiliation"] = University()
            });
        }

        return Script(new JsonArray(new JsonObject
        {
            ["@type"] = "Organization",
            ["@id"] = TeamId(origin),
            ["name"] = "IskoCheck team",
            ["description"] = "Student team at the Polytechnic University of the Philippines Sta. Mesa that builds and runs IskoCheck.",
            ["url"] = PageUrl(origin, tagalog, "/Privacy"),
            ["member"] = members
        }));
    }

    private static string PageUrl(string origin, bool tagalog, string path) =>
        origin + (tagalog ? TagalogUrls.PathFor(path) : path);

    private static string TeamId(string origin) => origin + "/Privacy#team";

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
