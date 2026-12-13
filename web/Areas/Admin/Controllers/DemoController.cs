using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Route("Admin/Demo")]
[Authorize(Roles = Roles.Admin)]
public class DemoController(
    DemoDataService demo,
    UserManager<ApplicationUser> users,
    IOptions<DemoOptions> options,
    ClockService clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        return View(await demo.CountAsync(HttpContext.RequestAborted));
    }

    [HttpPost("Randomize"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Randomize()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is not { } user) return Forbid();

        var r = await demo.RandomizeAsync(user.Id, HttpContext.RequestAborted);
        TempData["StatusMessage"] =
            $"Demo data created: {r.Windows} windows ({r.Open} open, {r.Limited} limited, {r.Closed} closed, {r.Unconfirmed} unconfirmed), {r.Reports} student reports and {r.Confirmations} confirmations.";
        if (r.SuspensionActive)
            TempData["StatusError"] =
                "An official suspension is active, so the board still shows Suspended (official). Suspensions cannot be removed.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Clear"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        var n = await demo.ClearAsync(HttpContext.RequestAborted);
        TempData["StatusMessage"] = $"Removed {n} demo rows.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Typhoon"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Typhoon()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        var homeUrl = Url.Action("Index", "Board", null, Request.Scheme)!;
        var endsAtUtc = await demo.StartTyphoonAsync(homeUrl, HttpContext.RequestAborted);
        var endsAt = clock.ToManila(endsAtUtc).ToString("h:mm tt");
        TempData["StatusMessage"] = $"Typhoon simulation started: every office shows Suspended (official) until {endsAt} Manila. Open boards and maps update automatically.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("TyphoonEnd"), ValidateAntiForgeryToken]
    public async Task<IActionResult> TyphoonEnd()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        await demo.EndTyphoonAsync(HttpContext.RequestAborted);
        TempData["StatusMessage"] = "Typhoon simulation ended.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<ApplicationUser?> ActiveAdminAsync()
    {
        var user = await users.GetUserAsync(User);
        return user is { IsActive: true } && await users.IsInRoleAsync(user, Roles.Admin) ? user : null;
    }
}
