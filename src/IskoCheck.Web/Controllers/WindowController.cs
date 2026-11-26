using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;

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

    private const string AlreadyConfirmedMessage = "You already confirmed this window today.";

    [HttpPost("{id:int}/Confirmation")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("public-post")]
    public async Task<IActionResult> Confirmation(int id, bool? matched)
    {
        var windowExists = await _db.ServiceWindows.AsNoTracking()
            .AnyAsync(w => w.Id == id && w.IsActive && w.Office!.IsActive);
        if (!windowExists)
        {
            return NotFound();
        }

        if (matched is null)
        {
            return RedirectToAction(nameof(Details), new { id });
        }

        var today = _clock.Today();
        var deviceHash = _deviceHasher.Hash(HttpContext);

        var alreadyConfirmed = await _db.Confirmations.AsNoTracking()
            .AnyAsync(c => c.ServiceWindowId == id
                           && c.ServiceDate == today
                           && c.DeviceHash == deviceHash);
        if (alreadyConfirmed)
        {
            TempData["StatusMessage"] = AlreadyConfirmedMessage;
            return RedirectToAction(nameof(Details), new { id });
        }

        _db.Confirmations.Add(new IskoCheck.Web.Models.Confirmation
        {
            ServiceWindowId = id,
            ServiceDate = today,
            Matched = matched.Value,
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime,
            DeviceHash = deviceHash
        });

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            TempData["StatusMessage"] = AlreadyConfirmedMessage;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };
}
