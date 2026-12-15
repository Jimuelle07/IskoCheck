using System.Text;
using System.Xml.Linq;
using IskoCheck.Web.Data;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IskoCheck.Web.Controllers;

// Crawler-facing files. No usage logging and no output caching.
[AllowAnonymous]
public class SeoController(AppDbContext db, IOptions<SiteOptions> site) : Controller
{
    private const string PlainText = "text/plain; charset=utf-8";

    [HttpGet("/robots.txt")]
    public IActionResult Robots() => Content(
        "User-agent: *\n" +
        "Allow: /\n" +
        "Disallow: /Admin/\n" +
        "Disallow: /Rep/\n" +
        "Disallow: /Account/\n" +
        "Disallow: /Student\n" +
        "Disallow: /Language/\n" +
        "Disallow: /hubs/\n" +
        "Disallow: /Home/\n" +
        "Disallow: /design/\n" +
        "Disallow: /signin-google\n" +
        "Disallow: /Board/Cards\n" +
        "Disallow: /Board/Office/\n" +
        "Disallow: /Map/Pins\n" +
        "Disallow: /Window/*/StudentReport\n" +
        "\n" +
        $"Sitemap: {site.Value.Origin}/sitemap.xml\n",
        PlainText);

    [HttpGet("/sitemap.xml")]
    public async Task<IActionResult> Sitemap()
    {
        var origin = site.Value.Origin;
        var officeIds = await db.Offices.AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .Select(o => o.Id)
            .ToListAsync();
        var windowIds = await db.ServiceWindows.AsNoTracking()
            .Where(w => w.IsActive && w.Office!.IsActive)
            .OrderBy(w => w.Office!.SortOrder).ThenBy(w => w.SortOrder).ThenBy(w => w.Name)
            .Select(w => w.Id)
            .ToListAsync();

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        // No lastmod/changefreq/priority: statuses change constantly and Google ignores the latter two.
        // Each page is listed in English and under /tl in Tagalog; the pages carry the hreflang links.
        var locations = new[] { "/", "/Map", "/Privacy" }
            .Concat(officeIds.Select(id => $"/Office/{id}"))
            .Concat(windowIds.Select(id => $"/Window/{id}"))
            .SelectMany(path => new[] { origin + path, origin + TagalogUrls.PathFor(path) });
        var urlset = new XElement(ns + "urlset",
            locations.Select(loc => new XElement(ns + "url", new XElement(ns + "loc", loc))));

        return Content("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + urlset.ToString(SaveOptions.DisableFormatting),
            "application/xml; charset=utf-8");
    }

    [HttpGet("/llms.txt")]
    public async Task<IActionResult> Llms()
    {
        var origin = site.Value.Origin;
        var offices = await db.Offices.AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .Select(o => new { o.Id, o.Name, o.Building, o.Hours, o.ContactNumber })
            .ToListAsync();
        var defaultHours = (await db.SystemSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == 1))?.DefaultOfficeHours;

        var text = new StringBuilder()
            .Append("# IskoCheck\n\n")
            .Append("> IskoCheck is a live status board for offices at the Polytechnic University of the Philippines (PUP) Sta. Mesa, Manila (A. Mabini Campus, Anonas St., Sta. Mesa, Manila 1016). Students check whether an office's service windows are open before travelling to campus, browse a campus map and share queue reports. It is a student project, not an official PUP service.\n\n")
            .Append("Window statuses: Open, Limited, Closed, Unconfirmed (no official post today) and Suspended (an official class or work suspension applies). Office representatives post the official status; students add queue reports (Short, Moderate, Long, Not moving). Statuses change during the day, so always link to the live page rather than quoting a status.\n\n")
            .Append("## Pages\n\n")
            .Append($"- [Status board]({origin}/): every office and service window with its current status\n")
            .Append($"- [Campus map]({origin}/Map): offices on a campus map, coloured by status\n")
            .Append($"- [Privacy notice]({origin}/Privacy): data IskoCheck collects and the team behind it\n")
            .Append($"- [Status board in Tagalog]({origin}/tl): each page above and every office and window page also has a Tagalog version under /tl\n\n");

        if (offices.Count > 0)
        {
            text.Append("## Offices\n\n");
            foreach (var office in offices)
            {
                var parts = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(office.Building)) parts.Add(OneLine(office.Building));
                var hours = office.Hours ?? defaultHours;
                if (!string.IsNullOrWhiteSpace(hours)) parts.Add("Hours: " + OneLine(hours));
                if (!string.IsNullOrWhiteSpace(office.ContactNumber)) parts.Add("Phone: " + OneLine(office.ContactNumber));

                text.Append($"- [{LinkText(office.Name)}]({origin}/Office/{office.Id})");
                if (parts.Count > 0) text.Append(": ").Append(string.Join("; ", parts));
                text.Append('\n');
            }
            text.Append('\n');
        }

        text.Append("## Official PUP sources\n\n")
            .Append("- [PUP website](https://www.pup.edu.ph/)\n")
            .Append("- [PUP announcements](https://www.pup.edu.ph/announcements/)\n")
            .Append("- [PUP contact directory](https://www.pup.edu.ph/about/contactinformation)\n");

        return Content(text.ToString(), PlainText);
    }

    // Admin-entered text stays on its list line and cannot end the Markdown link text early.
    private static string OneLine(string value) =>
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string LinkText(string value) =>
        OneLine(value).Replace(@"\", @"\\").Replace("[", @"\[").Replace("]", @"\]");
}
