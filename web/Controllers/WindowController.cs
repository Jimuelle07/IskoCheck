using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.ViewModels.Window;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
[Route("Window")]
public class WindowController : Controller
{
    private const int SettingsId = 1;
    public const string HumanCheckFailedMessage = "Your report was not sent. Reload the page and try again.";
    public const string ConfirmHumanCheckFailedMessage = "Your answer was not sent. Reload the page and try again.";
    public const string SignInRequiredMessage = "You already reported today. Sign in with Google to report again.";
    public const string SignedInCooldownMessage = "You reported this window in the last 5 minutes.";
    public const string ReportThanksMessage = "Thanks, your report is in.";
    public const string NoLevelMessage = "Choose how long the queue is, then submit.";
    public const string SuspendedReportMessage = "Queue reports are paused during an official suspension.";
    public const string ConfirmThanksMessage = "Thanks, your answer helps the next student.";
    public const string NoMatchChoiceMessage = "Choose whether the status matched what you saw.";
    public const string DecisionThanksMessage = "Thanks, noted.";
    private const string AlreadyConfirmedMessage = "You already confirmed this window today.";

    // Each form posts back to its own card: the redirect carries the card's id as the
    // fragment, and the card shows the message stored under its key.
    public const string ReportSection = "report";
    public const string ConfirmSection = "confirm";
    public const string DecisionSection = "decide";
    public static string FlashKey(string section) => $"Flash.{section}";
    public static string FlashKindKey(string section) => $"FlashKind.{section}";

    private static readonly HashSet<string> DecisionValues = new(StringComparer.Ordinal) { "Went", "DidNotGo", "WentLater" };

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
    private readonly BroadcastCoalescer _broadcast;
    private readonly TurnstileVerifier _turnstile;
    private readonly ILogger<WindowController> _logger;

    public WindowController(
        AppDbContext db,
        StatusResolver resolver,
        ClockService clock,
        TimeProvider time,
        DeviceHasher deviceHasher,
        BroadcastCoalescer broadcast,
        TurnstileVerifier turnstile,
        ILogger<WindowController> logger)
    {
        _db = db;
        _resolver = resolver;
        _clock = clock;
        _time = time;
        _deviceHasher = deviceHasher;
        _broadcast = broadcast;
        _turnstile = turnstile;
        _logger = logger;
    }

    [HttpPost("{id:int}/QueueReport"), ValidateAntiForgeryToken, EnableRateLimiting("public-post")]
    public async Task<IActionResult> QueueReport(int id, QueueLevel? queueLevel)
    {
        var exists = await _db.ServiceWindows
            .AnyAsync(w => w.Id == id && w.IsActive && w.Office!.IsActive);
        if (!exists)
        {
            return NotFound();
        }

        // Official suspensions (including the typhoon demo) close every window, so a queue report would mislead.
        var nowUtc = _time.GetUtcNow().UtcDateTime;
        if (await _db.Suspensions.AsNoTracking().ActiveAt(nowUtc).AnyAsync())
        {
            return BackTo(id, ReportSection, SuspendedReportMessage, success: false);
        }

        // Nothing picked: send the student back to the card instead of an error page.
        if (queueLevel is null && ModelState.IsValid)
        {
            return BackTo(id, ReportSection, NoLevelMessage, success: false);
        }

        // Enum binding also accepts numbers, so "7" binds; IsDefined rejects it.
        if (queueLevel is not { } level || !Enum.IsDefined(level))
        {
            return BadRequest();
        }

        if (!await HumanCheckPassedAsync())
        {
            return BackTo(id, ReportSection, HumanCheckFailedMessage, success: false);
        }

        var today = _clock.Today();
        var deviceHash = _deviceHasher.Hash(HttpContext);
        var studentAuth = await HttpContext.AuthenticateAsync("Student");
        var studentHash = studentAuth.Succeeded
            ? studentAuth.Principal?.FindFirst("student")?.Value
            : null;

        var lockKey = studentHash is null
            ? $"report:device:{deviceHash}:{today}"
            : $"report:student:{studentHash}:{id}";
        await using var tx = await _db.Database.BeginTransactionAsync();
        if (_db.Database.IsSqlServer())
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC sp_getapplock @Resource = {lockKey}, @LockMode = 'Exclusive', @LockOwner = 'Transaction'");
        }
        else
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))");
        }

        if (studentHash is null)
        {
            var alreadyReportedToday = await _db.QueueReports.AnyAsync(r =>
                r.DeviceHash == deviceHash && r.ServiceDate == today);
            if (alreadyReportedToday)
            {
                return BackTo(id, ReportSection, SignInRequiredMessage, success: false);
            }
        }
        else
        {
            var since = nowUtc - TimeSpan.FromMinutes(5);
            var reportedRecently = await _db.QueueReports.AnyAsync(r =>
                r.ServiceWindowId == id && r.StudentHash == studentHash && r.CreatedAtUtc > since);
            if (reportedRecently)
            {
                return BackTo(id, ReportSection, SignedInCooldownMessage, success: false);
            }
        }

        _db.QueueReports.Add(new QueueReport
        {
            ServiceWindowId = id,
            Level = level,
            CreatedAtUtc = nowUtc,
            ServiceDate = today,
            DeviceHash = deviceHash,
            StudentHash = studentHash
        });
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        // Same pattern as StatusController: broadcast only after the save, and never fail the post over it.
        try
        {
            await _broadcast.WindowUpdatedAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "windowUpdated broadcast failed for window {WindowId}", id);
        }

        return BackTo(id, ReportSection, ReportThanksMessage, success: true);
    }

    // This metric-only input has no daily limit, is not broadcast, and is never shown publicly.
    [HttpPost("{id:int}/Decision"), ValidateAntiForgeryToken, EnableRateLimiting("public-post")]
    public async Task<IActionResult> Decision(int id, string? value)
    {
        var exists = await _db.ServiceWindows
            .AnyAsync(w => w.Id == id && w.IsActive && w.Office!.IsActive);
        if (!exists)
        {
            return NotFound();
        }

        if (value is null || !DecisionValues.Contains(value))
        {
            return BadRequest();
        }

        _db.UsageEvents.Add(new UsageEvent
        {
            Type = UsageEventType.DecisionReported,
            ServiceWindowId = id,
            Value = value,
            DeviceHash = _deviceHasher.Hash(HttpContext),
            ServiceDate = _clock.Today(),
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime
        });
        await _db.SaveChangesAsync();

        return BackTo(id, DecisionSection, DecisionThanksMessage, success: true);
    }

    [HttpGet("{id:int}/StudentReport")]
    public async Task<IActionResult> StudentReport(int id, [FromServices] WindowStatusLoader loader)
    {
        var window = await _db.ServiceWindows.AsNoTracking()
            .Include(w => w.Office)
            .SingleOrDefaultAsync(w => w.Id == id && w.IsActive && w.Office!.IsActive);
        if (window is null)
            return NotFound();

        var snapshot = await loader.LoadAsync([window]);
        return PartialView("_LiveStatus", snapshot.Windows[0].Status);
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

        var activeSuspension = await _db.Suspensions.AsNoTracking().ActiveAt(nowUtc).FirstOrDefaultAsync();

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

        var deviceHash = _deviceHasher.Hash(HttpContext);

        // This device's answers today, so the page shows them instead of asking again.
        var myConfirmation = await _db.Confirmations.AsNoTracking()
            .Where(c => c.ServiceWindowId == id && c.ServiceDate == today && c.DeviceHash == deviceHash)
            .Select(c => (bool?)c.Matched)
            .FirstOrDefaultAsync();

        var myDecision = await _db.UsageEvents.AsNoTracking()
            .Where(e => e.Type == UsageEventType.DecisionReported
                        && e.ServiceWindowId == id
                        && e.ServiceDate == today
                        && e.DeviceHash == deviceHash)
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Select(e => e.Value)
            .FirstOrDefaultAsync();

        if (!CrawlerDetector.IsCrawler(Request))
        {
            _db.UsageEvents.Add(new UsageEvent
            {
                Type = UsageEventType.WindowViewed,
                ServiceWindowId = window.Id,
                DeviceHash = deviceHash,
                ServiceDate = today,
                CreatedAtUtc = nowUtc
            });
            await _db.SaveChangesAsync();
        }

        return View(new WindowDetailsViewModel
        {
            WindowId = window.Id,
            OfficeId = window.OfficeId,
            WindowName = window.Name,
            OfficeName = window.Office.Name,
            WindowDescription = WindowDescriptionText.ForPublic(window.Description),
            Status = status,
            Matched = myConfirmation,
            Decision = myDecision
        });
    }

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
            return BackTo(id, ConfirmSection, NoMatchChoiceMessage, success: false);
        }

        if (!await HumanCheckPassedAsync())
        {
            return BackTo(id, ConfirmSection, ConfirmHumanCheckFailedMessage, success: false);
        }

        var today = _clock.Today();
        var deviceHash = _deviceHasher.Hash(HttpContext);

        var alreadyConfirmed = await _db.Confirmations.AsNoTracking()
            .AnyAsync(c => c.ServiceWindowId == id
                           && c.ServiceDate == today
                           && c.DeviceHash == deviceHash);
        if (alreadyConfirmed)
        {
            return BackTo(id, ConfirmSection, AlreadyConfirmedMessage, success: false);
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
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return BackTo(id, ConfirmSection, AlreadyConfirmedMessage, success: false);
        }

        return BackTo(id, ConfirmSection, ConfirmThanksMessage, success: true);
    }

    private Task<bool> HumanCheckPassedAsync() => _turnstile.VerifyAsync(
        Request.HasFormContentType ? Request.Form["cf-turnstile-response"].ToString() : string.Empty,
        HttpContext.RequestAborted);

    private RedirectToActionResult BackTo(int id, string section, string message, bool success)
    {
        TempData[FlashKey(section)] = message;
        TempData[FlashKindKey(section)] = success ? "success" : "warning";
        return RedirectToAction(nameof(Details), null, new { id }, section);
    }}
