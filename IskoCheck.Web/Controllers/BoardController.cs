using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Board;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
public class BoardController : Controller
{
    private const int SettingsId = 1;

    private static readonly SystemSettings DefaultSettings = new()
    {
        Id = SettingsId,
        StalenessThresholdMinutes = 240,
        ServiceHoursStart = new TimeOnly(8, 0),
        ServiceHoursEnd = new TimeOnly(17, 0)
    };

    private readonly AppDbContext _db;
    private readonly StatusResolver _resolver;
    private readonly ClockService _clock;
    private readonly TimeProvider _time;

    private readonly DeviceHasher _hasher;

    public BoardController(
        AppDbContext db,
        StatusResolver resolver,
        ClockService clock,
        TimeProvider time,
        DeviceHasher hasher)
    {
        _db = db;
        _resolver = resolver;
        _clock = clock;
        _time = time;
        _hasher = hasher;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var model = await LoadBoardAsync();

        _db.UsageEvents.Add(new UsageEvent
        {
            Type = UsageEventType.BoardViewed,
            DeviceHash = _hasher.Hash(HttpContext),
            ServiceDate = _clock.Today(),
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime
        });
        await _db.SaveChangesAsync();

        return View(model);
    }

    // Fragment for the live refresh: no layout, and never logs usage (it runs every 60 s).
    [HttpGet]
    public async Task<IActionResult> Cards() => PartialView("_Cards", await LoadBoardAsync());

    private async Task<BoardViewModel> LoadBoardAsync()
    {
        var nowUtc = _time.GetUtcNow().UtcDateTime;
        var today = _clock.Today();

        var windows = await _db.ServiceWindows.AsNoTracking()
            .Include(w => w.Office)
            .Where(w => w.IsActive && w.Office!.IsActive)
            .OrderBy(w => w.Office!.SortOrder).ThenBy(w => w.Office!.Name)
            .ThenBy(w => w.SortOrder).ThenBy(w => w.Name)
            .ToListAsync();

        var windowIds = windows.Select(w => w.Id).ToList();

        var latestPosts = (await _db.OfficeStatuses.AsNoTracking()
            .Where(s => windowIds.Contains(s.ServiceWindowId))
            .Where(s => !_db.OfficeStatuses.Any(n =>
                n.ServiceWindowId == s.ServiceWindowId
                && (n.PostedAtUtc > s.PostedAtUtc
                    || (n.PostedAtUtc == s.PostedAtUtc && n.Id > s.Id))))
            .ToListAsync())
            .ToDictionary(s => s.ServiceWindowId);

        var latestReports = (await _db.QueueReports.AsNoTracking()
            .Where(r => windowIds.Contains(r.ServiceWindowId))
            .Where(r => !_db.QueueReports.Any(n =>
                n.ServiceWindowId == r.ServiceWindowId
                && (n.CreatedAtUtc > r.CreatedAtUtc
                    || (n.CreatedAtUtc == r.CreatedAtUtc && n.Id > r.Id))))
            .ToListAsync())
            .ToDictionary(r => r.ServiceWindowId);

        var reportCounts = await _db.QueueReports.AsNoTracking()
            .Where(r => windowIds.Contains(r.ServiceWindowId) && r.ServiceDate == today)
            .GroupBy(r => r.ServiceWindowId)
            .Select(g => new { WindowId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.WindowId, x => x.Count);

        var active = await _db.Suspensions.AsNoTracking()
            .Where(s => s.StartsAtUtc <= nowUtc && s.EndsAtUtc > nowUtc)
            .OrderByDescending(s => s.PublishedAtUtc).ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync();

        var settings = await _db.SystemSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == SettingsId) ?? DefaultSettings;

        var cards = windows.Select(w => new BoardCardViewModel
        {
            WindowId = w.Id,
            OfficeName = w.Office!.Name,
            WindowName = w.Name,
            WindowDescription = w.Description,
            Status = _resolver.Resolve(
                w,
                latestPosts.GetValueOrDefault(w.Id),
                active,
                latestReports.GetValueOrDefault(w.Id),
                reportCounts.GetValueOrDefault(w.Id),
                nowUtc,
                settings)
        }).ToList();

        // Resolve the banner on its own so it still shows when there are no windows.
        var banner = active is null
            ? null
            : _resolver.Resolve(new ServiceWindow(), null, active, null, 0, nowUtc, settings).SuspensionBanner;

        return new BoardViewModel { Banner = banner, Cards = cards };
    }
}