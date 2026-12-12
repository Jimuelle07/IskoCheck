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
    DemoDataService demo,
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
        return View(new OfficeStatusViewModel { Office = office, Windows = snapshot.Windows });
    }

    [HttpPost("{officeId:int}/All"), ValidateAntiForgeryToken]
    public Task<IActionResult> All(int officeId, PostStatusInputModel input) => SaveAsync(officeId, input, bulk: true);

    [HttpPost("{officeId:int}/Window"), ValidateAntiForgeryToken]
    public Task<IActionResult> Window(int officeId, PostStatusInputModel input) => SaveAsync(officeId, input, bulk: false);

    [HttpPost("Demo/Randomize"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DemoRandomize()
    {
        if (!await IsActiveAdminAsync()) return Forbid();

        var result = await demo.RandomizeAsync(HttpContext.RequestAborted);
        if (result is null)
            TempData["StatusError"] = "No active windows to randomize.";
        else
            TempData["StatusMessage"] =
                $"Demo data ready: {result.Windows} windows randomized, {result.QueueReports} queue reports, {result.Confirmations} confirmations. " +
                $"Statuses stay fresh until {clock.ToManila(result.FreshUntilUtc).ToString("h:mm tt", CultureInfo.InvariantCulture)} (Manila).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Demo/Clear"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DemoClear()
    {
        if (!await IsActiveAdminAsync()) return Forbid();

        var result = await demo.ClearAsync(HttpContext.RequestAborted);
        TempData["StatusMessage"] = result.IsEmpty
            ? "No demo data to clear."
            : $"Demo data cleared: {result.Statuses} statuses, {result.QueueReports} queue reports, {result.Confirmations} confirmations removed.";
        return RedirectToAction(nameof(Index));
    }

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
