using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Map;
using IskoCheck.Web.ViewModels.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
public class MapController(
    AppDbContext db,
    WindowStatusLoader loader,
    ClockService clock,
    TimeProvider time,
    DeviceHasher deviceHasher) : Controller
{
    // Log one MapViewed event per page load.
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery(Name = "office")] int? officeId)
    {
        var nowUtc = time.GetUtcNow().UtcDateTime;

        if (!CrawlerDetector.IsCrawler(Request))
        {
            db.UsageEvents.Add(new UsageEvent
            {
                Type = UsageEventType.MapViewed,
                DeviceHash = deviceHasher.Hash(HttpContext),
                ServiceDate = clock.Today(),
                CreatedAtUtc = nowUtc
            });

            await db.SaveChangesAsync();
        }
        var offices = await db.Offices.AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .Select(o => new MapOfficeOptionViewModel
            {
                Id = o.Id,
                Name = o.Name,
                Building = o.Building,
                HasMapPin = o.Latitude.HasValue && o.Longitude.HasValue &&
                    o.Latitude >= CampusBounds.South && o.Latitude <= CampusBounds.North &&
                    o.Longitude >= CampusBounds.West && o.Longitude <= CampusBounds.East
            })
            .ToListAsync();

        return View(new MapPageViewModel { OfficeId = officeId, Offices = offices });
    }

    // JSON for map.js: one pin per active office. Reads only; never logs usage.
    [HttpGet]
    public async Task<IActionResult> Pins()
    {
        var offices = await db.Offices.AsNoTracking()
            .Where(o => o.IsActive && o.Latitude.HasValue && o.Longitude.HasValue &&
                o.Latitude >= CampusBounds.South && o.Latitude <= CampusBounds.North &&
                o.Longitude >= CampusBounds.West && o.Longitude <= CampusBounds.East)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .ToListAsync();

        var snapshot = await loader.LoadAsync();
        var windowsByOffice = snapshot.Windows.ToLookup(w => w.Window.OfficeId);

        var suspension = snapshot.Banner is null ? null : new MapSuspensionViewModel
        {
            Key = snapshot.Banner.Key,
            Title = snapshot.Banner.Title,
            Type = snapshot.Banner.Type.ToString(),
            Source = SuspensionSourceNames.Display(snapshot.Banner.SourceKind),
            SourceUrl = snapshot.Banner.SourceUrl,
            Age = snapshot.Banner.AgeText
        };

        var pins = offices.Select(o =>
        {
            var windows = windowsByOffice[o.Id].ToList();
            var hours = o.Hours ?? snapshot.DefaultOfficeHours;
            return new MapPinViewModel
            {
                OfficeId = o.Id,
                Name = o.Name,
                Building = o.Building,
                Hours = hours,
                OpenDays = OfficeHours.OpenDays(hours),
                // The query excludes offices without both coordinates.
                Lat = o.Latitude.GetValueOrDefault(),
                Lng = o.Longitude.GetValueOrDefault(),
                WorstState = WorstState(windows.Select(w => w.Status.State), suspension is not null).ToString(),
                Windows = windows.Select(w => ToWindow(w.Status)).ToList(),
                Suspension = suspension
            };
        }).ToList();

        return Json(pins);
    }

    /// <summary>
    /// The pin's state: Suspended while a suspension applies, otherwise the most favourable window
    /// state, Open > Limited > Closed > Unconfirmed. An office with no windows is Unconfirmed.
    /// </summary>
    internal static DisplayState WorstState(IEnumerable<DisplayState> states, bool suspended) =>
        // DisplayState declares Open, Limited, Closed, Unconfirmed in that order, so the lowest is the best.
        suspended ? DisplayState.Suspended : states.DefaultIfEmpty(DisplayState.Unconfirmed).Min();

    private static MapWindowViewModel ToWindow(WindowStatusView s) => new()
    {
        Id = s.WindowId,
        Name = s.WindowName,
        DisplayState = s.State.ToString(),
        Label = s.Label,
        Source = s.SourceLine,
        Age = s.AgeText,
        Cutoff = s.CutoffReached,
        Note = s.Note,
        StudentReport = s.StudentReport.Hidden ? null : s.StudentReport.HasRecentReport
            ? string.Join(" · ", new[]
                {
                    s.StudentReport.LevelText, s.StudentReport.AgeText,
                    s.StudentReport.CountText, s.StudentReport.ConflictNote
                }.Where(p => !string.IsNullOrEmpty(p)))
            : s.StudentReport.Message ?? StudentReportView.NoRecentReportsText
    };
}
