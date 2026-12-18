using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels.Admin;
using IskoCheck.Web.Services;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
public class WindowsController : Controller
{
    private const string DuplicateNameMessage = "A window with this name already exists in the selected office.";

    private readonly AppDbContext _db;
    private readonly WindowStatusLoader _statuses;
    private readonly BroadcastCoalescer _broadcast;
    private readonly IStringLocalizer<WindowsController> _localizer;

    public WindowsController(AppDbContext db, WindowStatusLoader statuses, BroadcastCoalescer broadcast,
        IStringLocalizer<WindowsController> localizer)
    {
        _db = db;
        _statuses = statuses;
        _broadcast = broadcast;
        _localizer = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? officeId)
    {
        var officeOptions = await LoadOfficeOptionsAsync();
        officeOptions.Insert(0, new SelectListItem { Value = string.Empty, Text = _localizer["All offices"].Value });

        var windows = await LoadWindowsAsync(officeId);

        var model = new WindowIndexViewModel
        {
            OfficeId = officeId,
            Offices = officeOptions,
            Windows = windows
        };

        return View(model);
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> BoardStatuses(int? officeId)
    {
        var windows = await LoadWindowsAsync(officeId);
        Response.Headers["X-Admin-Window-Statuses"] = "1";
        return PartialView("_BoardStatuses", windows);
    }

    private async Task<List<WindowListItemViewModel>> LoadWindowsAsync(int? officeId)
    {
        var query = _db.ServiceWindows.AsNoTracking().Include(w => w.Office).AsQueryable();
        if (officeId is not null)
            query = query.Where(w => w.OfficeId == officeId);

        var windows = await query.OrderBy(w => w.Office!.Name)
            .ThenBy(w => w.SortOrder).ThenBy(w => w.Name).ToListAsync();
        var snapshot = await _statuses.LoadAsync(
            windows.Where(w => w.IsActive && w.Office!.IsActive).ToList());
        var statuses = snapshot.Windows.ToDictionary(w => w.Window.Id, w => w.Status);
        return windows.Select(w => new WindowListItemViewModel
        {
            Id = w.Id,
            OfficeId = w.OfficeId,
            OfficeName = w.Office!.Name,
            Name = w.Name,
            RoleLabel = w.RoleLabel,
            SortOrder = w.SortOrder,
            IsActive = w.IsActive,
            BoardStatus = statuses.GetValueOrDefault(w.Id)
        }).ToList();
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var model = new WindowFormViewModel
        {
            Offices = await LoadOfficeOptionsAsync()
        };
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(WindowFormViewModel model)
    {
        model.Offices = await LoadOfficeOptionsAsync();

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        if (await NameTakenAsync(model.Name, model.OfficeId, exceptId: 0))
        {
            ModelState.AddModelError(nameof(model.Name), _localizer[DuplicateNameMessage].Value);
            return View(model);
        }

        var window = new ServiceWindow();
        model.ApplyTo(window);

        _db.ServiceWindows.Add(window);

        if (!await TrySaveAsync())
        {
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var window = await _db.ServiceWindows.AsNoTracking().SingleOrDefaultAsync(w => w.Id == id);
        if (window is null)
        {
            return NotFound();
        }

        var model = WindowFormViewModel.From(window);
        model.Offices = await LoadOfficeOptionsAsync();

        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, WindowFormViewModel model)
    {
        var window = await _db.ServiceWindows.SingleOrDefaultAsync(w => w.Id == id);
        if (window is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            model.Offices = await LoadOfficeOptionsAsync();
            return View(model);
        }

        if (await NameTakenAsync(model.Name, model.OfficeId, exceptId: id))
        {
            ModelState.AddModelError(nameof(model.Name), _localizer[DuplicateNameMessage].Value);
            model.Offices = await LoadOfficeOptionsAsync();
            return View(model);
        }

        model.ApplyTo(window);

        if (!await TrySaveAsync())
        {
            model.Offices = await LoadOfficeOptionsAsync();
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        return await SetActiveAsync(id, false);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reactivate(int id)
    {
        return await SetActiveAsync(id, true);
    }

    private async Task<IActionResult> SetActiveAsync(int id, bool isActive)
    {
        var window = await _db.ServiceWindows.SingleOrDefaultAsync(w => w.Id == id);
        if (window is null)
        {
            return NotFound();
        }

        window.IsActive = isActive;
        await _db.SaveChangesAsync();
        await _broadcast.BoardChangedAsync();

        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> NameTakenAsync(string name, int officeId, int exceptId)
    {
        var trimmed = name.Trim();
        return await _db.ServiceWindows
            .AnyAsync(w => w.OfficeId == officeId && w.Name == trimmed && w.Id != exceptId);
    }

    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
            await _broadcast.BoardChangedAsync();
            return true;
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            ModelState.AddModelError(nameof(WindowFormViewModel.Name), _localizer[DuplicateNameMessage].Value);
            return false;
        }
    }

    private async Task<List<SelectListItem>> LoadOfficeOptionsAsync()
    {
        return await _db.Offices
            .AsNoTracking()
            .OrderBy(o => o.Name)
            .Select(o => new SelectListItem { Value = o.Id.ToString(), Text = o.Name })
            .ToListAsync();
    }
}