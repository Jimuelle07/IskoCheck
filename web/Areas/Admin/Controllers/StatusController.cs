using System.Globalization;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Admin;
using IskoCheck.Web.ViewModels.Rep;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Route("Admin/Status")]
[Authorize(Roles = Roles.Admin)]
public class StatusController(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    WindowStatusLoader statuses,
    StatusPostingService posting,
    ClockService clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        if (!await IsActiveAdminAsync()) return Forbid();

        var offices = await db.Offices.AsNoTracking().Where(o => o.IsActive)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name).ToListAsync();
        var snapshot = await statuses.LoadAsync();
        var byOffice = snapshot.Windows.ToLookup(w => w.Window.OfficeId);
        return View(offices.Select(o => new OfficeStatusViewModel
        {
            Office = o,
            Windows = byOffice[o.Id].ToList()
        }).ToList());
    }

    [HttpGet("{officeId:int}")]
    public async Task<IActionResult> Office(int officeId)
    {
        if (!await IsActiveAdminAsync()) return Forbid();

        var office = await db.Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Id == officeId && o.IsActive);
        if (office is null) return NotFound();
        var windows = await db.ServiceWindows.AsNoTracking().Include(w => w.Office)
            .Where(w => w.OfficeId == officeId && w.IsActive)
            .OrderBy(w => w.SortOrder).ThenBy(w => w.Name).ToListAsync();
        var snapshot = await statuses.LoadAsync(windows);
        var windowIds = windows.Select(window => window.Id).ToArray();
        var today = clock.Today();
        var todayPosts = await db.OfficeStatuses.AsNoTracking()
            .Where(status => windowIds.Contains(status.ServiceWindowId) && status.ServiceDate == today)
            .OrderByDescending(status => status.PostedAtUtc)
            .ThenByDescending(status => status.Id)
            .ToListAsync();
        var latestByWindow = new Dictionary<int, OfficeStatus>();
        foreach (var post in todayPosts)
        {
            latestByWindow.TryAdd(post.ServiceWindowId, post);
        }

        var todayForms = windows.ToDictionary(window => window.Id, window =>
        {
            var post = latestByWindow.GetValueOrDefault(window.Id);
            return new PostStatusInputModel
            {
                ServiceWindowId = window.Id,
                State = post?.State,
                Note = post?.Note,
                CutoffReached = post?.CutoffReached ?? false,
                CurrentStatusText = post is null
                    ? "No post yet today"
                    : $"Current: {post.State} · posted {clock.ToManila(post.PostedAtUtc).ToString("h:mm tt", CultureInfo.InvariantCulture)}"
            };
        });

        return View(new OfficeStatusViewModel { Office = office, Windows = snapshot.Windows, TodayForms = todayForms });
    }

    [HttpPost("{officeId:int}/All"), ValidateAntiForgeryToken]
    public Task<IActionResult> All(int officeId, PostStatusInputModel input) => SaveAsync(officeId, input, bulk: true);

    [HttpPost("{officeId:int}/Window"), ValidateAntiForgeryToken]
    public Task<IActionResult> Window(int officeId, PostStatusInputModel input) => SaveAsync(officeId, input, bulk: false);

    private async Task<bool> IsActiveAdminAsync()
    {
        var user = await users.GetUserAsync(User);
        return user is { IsActive: true } && await users.IsInRoleAsync(user, Roles.Admin);
    }

    private async Task<IActionResult> SaveAsync(int officeId, PostStatusInputModel input, bool bulk)
    {
        var user = await users.GetUserAsync(User);
        if (user is null || !user.IsActive || !await users.IsInRoleAsync(user, Roles.Admin)) return Forbid();

        var office = await db.Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Id == officeId && o.IsActive);
        if (office is null) return NotFound();
        var query = db.ServiceWindows.AsNoTracking().Where(w => w.OfficeId == officeId && w.IsActive);
        if (!bulk) query = query.Where(w => w.Id == input.ServiceWindowId);
        var windows = await query.ToListAsync();
        if (!bulk && windows.Count == 0) return Forbid();

        if (!ModelState.IsValid)
        {
            TempData["StatusError"] = "Your post was not saved. Choose Open, Limited or Closed and keep the note to 140 characters.";
            return RedirectToAction(nameof(Office), new { officeId });
        }
        if (windows.Count == 0)
        {
            TempData["StatusError"] = "This office has no active windows to update.";
            return RedirectToAction(nameof(Office), new { officeId });
        }

        await posting.PostAsync(
            windows,
            new StatusPost(input.State!.Value, input.Note, input.CutoffReached),
            user,
            "Admin",
            HttpContext.RequestAborted);

        TempData["StatusMessage"] = bulk
            ? $"{office.Name}: {windows.Count} {(windows.Count == 1 ? "window" : "windows")} set to {input.State}."
            : $"{windows[0].Name} set to {input.State}.";
        return RedirectToAction(nameof(Office), new { officeId });
    }
}
