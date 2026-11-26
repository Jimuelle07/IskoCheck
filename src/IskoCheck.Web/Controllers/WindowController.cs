using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
[Route("Window")]
public class WindowController : Controller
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
    private readonly DeviceHasher _deviceHasher;

    public WindowController(
        AppDbContext db,
        StatusResolver resolver,
        ClockService clock,
        TimeProvider time,
        DeviceHasher deviceHasher)
    {
        _db = db;
        _resolver = resolver;
        _clock = clock;
        _time = time;
        _deviceHasher = deviceHasher;
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var window = await _db.ServiceWindows.AsNoTracking()
            .Include(w => w.Office)
            .SingleOrDefaultAsync(w => w.Id == id && w.IsActive && w.Office!.IsActive);

        if (window?.Office is null)
        {
            return NotFound();
        }

        var nowUtc = _time.GetUtcNow().UtcDateTime;
        var today = _clock.Today();

        var latestStatus = await _db.OfficeStatuses.AsNoTracking()
            .Where(s => s.ServiceWindowId == id)
            .OrderByDescending(s => s.PostedAtUtc)
            .ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync();

        var activeSuspension = await _db.Suspensions.AsNoTracking()
            .Where(s => s.StartsAtUtc <= nowUtc && s.EndsAtUtc > nowUtc)
            .OrderByDescending(s => s.PublishedAtUtc)
            .ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync();

        var latestReport = await _db.QueueReports.AsNoTracking()
            .Where(r => r.ServiceWindowId == id)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync();

        var reportsToday = await _db.QueueReports.AsNoTracking()
            .CountAsync(r => r.ServiceWindowId == id && r.ServiceDate == today);

        var settings = await _db.SystemSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == SettingsId) ?? DefaultSettings;

        var status = _resolver.Resolve(
            window,
            latestStatus,
            activeSuspension,
            latestReport,
            reportsToday,
            nowUtc,
            settings);

        _db.UsageEvents.Add(new UsageEvent
        {
            Type = UsageEventType.WindowViewed,
            ServiceWindowId = window.Id,
            DeviceHash = _deviceHasher.Hash(HttpContext),
            ServiceDate = today,
            CreatedAtUtc = nowUtc
        });
        await _db.SaveChangesAsync();

        return View(new WindowDetailsViewModel
        {
            WindowId = window.Id,
            WindowName = window.Name,
            OfficeName = window.Office.Name,
            WindowDescription = window.Description,
            Status = status
        });
    }
}
