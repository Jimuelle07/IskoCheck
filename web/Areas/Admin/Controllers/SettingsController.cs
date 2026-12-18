using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Admin;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
public class SettingsController : Controller
{
    private const int SettingsId = 1; // the single SystemSettings row
    private const string SavedMessage = "Settings saved.";

    private readonly AppDbContext _db;
    private readonly BroadcastCoalescer _broadcast;
    private readonly IStringLocalizer<SettingsController> _localizer;

    public SettingsController(AppDbContext db, BroadcastCoalescer broadcast, IStringLocalizer<SettingsController> localizer)
    {
        _db = db;
        _broadcast = broadcast;
        _localizer = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var settings = await _db.SystemSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == SettingsId);

        // No row yet (DbSeeder creates it): show the form defaults.
        return View(settings is null ? new SettingsViewModel() : SettingsViewModel.From(settings));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SettingsViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var settings = await _db.SystemSettings.SingleOrDefaultAsync(s => s.Id == SettingsId);
        if (settings is null)
        {
            // Id is always 1, so this can never become a second row.
            settings = new SystemSettings { Id = SettingsId };
            _db.SystemSettings.Add(settings);
        }

        settings.StalenessThresholdMinutes = model.StalenessThresholdMinutes;
        settings.ServiceHoursStart = model.ServiceHoursStart;
        settings.ServiceHoursEnd = model.ServiceHoursEnd;
        settings.ServiceDays = model.ServiceDays.Trim();

        await _db.SaveChangesAsync();
        await _broadcast.BoardChangedAsync();

        TempData["StatusMessage"] = _localizer[SavedMessage].Value;
        return RedirectToAction(nameof(Index));
    }
}