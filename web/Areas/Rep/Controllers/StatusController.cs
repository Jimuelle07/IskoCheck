using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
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
    private readonly StatusPostingService _posting;
    private readonly ClockService _clock;

    public StatusController(
        UserManager<ApplicationUser> userManager,
        AppDbContext db,
        StatusPostingService posting,
        ClockService clock)
    {
        _userManager = userManager;
        _db = db;
        _posting = posting;
        _clock = clock;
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

        var windowIds = cards.Select(card => card.WindowId).ToArray();
        var today = _clock.Today();
        var todayPosts = await _db.OfficeStatuses.AsNoTracking()
            .Where(status => windowIds.Contains(status.ServiceWindowId) && status.ServiceDate == today)
            .OrderByDescending(status => status.PostedAtUtc)
            .ThenByDescending(status => status.Id)
            .ToListAsync();
        var latestByWindow = new Dictionary<int, OfficeStatus>();
        foreach (var post in todayPosts)
        {
            latestByWindow.TryAdd(post.ServiceWindowId, post);
        }

        foreach (var card in cards)
        {
            var post = latestByWindow.GetValueOrDefault(card.WindowId);
            card.PostForm = new PostStatusInputModel
            {
                ServiceWindowId = card.WindowId,
                State = post?.State,
                Note = post?.Note,
                CutoffReached = post?.CutoffReached ?? false,
                CurrentStatusText = post is null
                    ? "No post yet today"
                    : $"Current: {post.State} · posted {_clock.ToManila(post.PostedAtUtc).ToString("h:mm tt", CultureInfo.InvariantCulture)}"
            };
        }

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

        await _posting.PostAsync(
            [window],
            new StatusPost(input.State!.Value, input.Note, input.CutoffReached),
            user,
            window.RoleLabel,
            HttpContext.RequestAborted);

        TempData["StatusMessage"] = $"Status posted for {window.Name}.";
        return RedirectToAction(nameof(Index));
    }
}