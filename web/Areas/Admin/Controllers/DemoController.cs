using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Route("Admin/Demo")]
[Authorize(Roles = Roles.Admin)]
public class DemoController(
    DemoDataService demo,
    UserManager<ApplicationUser> users,
    IOptions<DemoOptions> options,
    ClockService clock,
    IStringLocalizer<DemoController> localizer) : Controller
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
        TempData["StatusMessage"] = localizer[
            "Demo data created: {0} windows ({1} open, {2} limited, {3} closed, {4} unconfirmed), {5} student reports and {6} confirmations.",
            r.Windows, r.Open, r.Limited, r.Closed, r.Unconfirmed, r.Reports, r.Confirmations].Value;
        if (r.SuspensionActive)
            TempData["StatusError"] = localizer[
                "An official suspension is active, so the board still shows Suspended (official). Suspensions cannot be removed."].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Clear"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        var n = await demo.ClearAsync(HttpContext.RequestAborted);
        TempData["StatusMessage"] = localizer["Removed {0} demo rows.", n].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Typhoon"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Typhoon()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        var endsAtUtc = await demo.StartTyphoonAsync(HttpContext.RequestAborted);
        var endsAt = clock.ToManila(endsAtUtc).ToString("h:mm tt");
        TempData["StatusMessage"] = localizer[
            "Typhoon simulation started: every office shows Suspended (official) until {0} Manila. Open boards and maps update automatically.",
            endsAt].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("TyphoonEnd"), ValidateAntiForgeryToken]
    public async Task<IActionResult> TyphoonEnd()
    {
        if (!options.Value.Enabled) return NotFound();
        if (await ActiveAdminAsync() is null) return Forbid();

        await demo.EndTyphoonAsync(HttpContext.RequestAborted);
        TempData["StatusMessage"] = localizer["Typhoon simulation ended."].Value;
        return RedirectToAction(nameof(Index));
    }

    private async Task<ApplicationUser?> ActiveAdminAsync()
    {
        var user = await users.GetUserAsync(User);
        return user is { IsActive: true } && await users.IsInRoleAsync(user, Roles.Admin) ? user : null;
    }
}
