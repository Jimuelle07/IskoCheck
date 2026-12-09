using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Rep;

namespace IskoCheck.Web.Areas.Rep.Controllers;

[Area("Rep")]
[Route("Rep")]
[Authorize(Roles = Roles.OfficeRep)]
public class StatusController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ClockService _clock;
    private readonly IHubContext<StatusHub> _hub;
    private readonly ILogger<StatusController> _logger;

    public StatusController(
        UserManager<ApplicationUser> userManager,
        AppDbContext db,
        TimeProvider timeProvider,
        ClockService clock,
        IHubContext<StatusHub> hub,
        ILogger<StatusController> logger)
    {
        _userManager = userManager;
        _db = db;
        _timeProvider = timeProvider;
        _clock = clock;
        _hub = hub;
        _logger = logger;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var user = await _userManager.GetUserAsync(User);

        // An inactive rep is refused on the very next request (D4), even
        // if their login cookie is still valid.
        if (user is null || !user.IsActive)
        {
            return Forbid();
        }

        var cards = await _db.RepWindowAssignments
            .AsNoTracking()
            .Where(a => a.UserId == user.Id
                     && a.ServiceWindow!.IsActive
                     && a.ServiceWindow.Office!.IsActive)
            .OrderBy(a => a.ServiceWindow!.Office!.SortOrder)
            .ThenBy(a => a.ServiceWindow!.SortOrder)
            .Select(a => new RepWindowCardViewModel
            {
                WindowId = a.ServiceWindow!.Id,
                WindowName = a.ServiceWindow.Name,
                OfficeName = a.ServiceWindow.Office!.Name
            })
            .ToListAsync();

        return View(cards);
    }

    // Append-only: every post is a new OfficeStatus row. There is no update
    // or delete action on purpose.
    [HttpPost("Status/Post"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Post(PostStatusInputModel input)
    {
        if (!ModelState.IsValid)
        {
            TempData["StatusError"] = "Your post was not saved. Choose Open, Limited or Closed and keep the note to 140 characters.";
            return RedirectToAction(nameof(Index));
        }

        var user = await _userManager.GetUserAsync(User);

        // Re-check role and IsActive on every post (D4); the cookie alone is not trusted.
        if (user is null || !User.IsInRole(Roles.OfficeRep) || !user.IsActive)
        {
            return Forbid();
        }

        var assigned = await _db.RepWindowAssignments
            .AnyAsync(a => a.UserId == user.Id && a.ServiceWindowId == input.ServiceWindowId);
        if (!assigned)
        {
            return Forbid();
        }

        var window = await _db.ServiceWindows
            .Include(w => w.Office)
            .SingleOrDefaultAsync(w => w.Id == input.ServiceWindowId);
        if (window is null || !window.IsActive || window.Office is null || !window.Office.IsActive)
        {
            return Forbid();
        }

        var note = input.Note?.Trim();
        _db.OfficeStatuses.Add(new OfficeStatus
        {
            ServiceWindowId = window.Id,
            State = input.State!.Value,
            Note = string.IsNullOrEmpty(note) ? null : note,
            CutoffReached = input.CutoffReached,
            PostedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            ServiceDate = _clock.Today(),
            PostedByUserId = user.Id,
            RoleLabelSnapshot = window.RoleLabel
        });
        await _db.SaveChangesAsync();

        // Nudge open boards only after the row is committed. The payload is the id
        // alone. The save already succeeded, so a failed broadcast is logged rather
        // than shown to the rep; board.js's 60-second refresh covers the missed event.
        try
        {
            await _hub.Clients.All.SendAsync(StatusHub.WindowUpdated, window.Id);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "windowUpdated broadcast failed for window {WindowId}", window.Id);
        }

        TempData["StatusMessage"] = $"Status posted for {window.Name}.";
        return RedirectToAction(nameof(Index));
    }
}