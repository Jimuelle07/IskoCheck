using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Admin;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
public class OfficesController : Controller
{
    private const string DuplicateNameMessage = "An office with this name already exists.";
    private const string CreatedMessage = "{0} has been created.";
    private const string UpdatedMessage = "{0} has been updated.";
    private const string DeactivatedMessage = "{0} has been deactivated.";
    private const string ReactivatedMessage = "{0} has been reactivated.";

    private readonly AppDbContext _db;
    private readonly BroadcastCoalescer _broadcast;

    public OfficesController(AppDbContext db, BroadcastCoalescer broadcast)
    {
        _db = db;
        _broadcast = broadcast;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var offices = await _db.Offices
            .AsNoTracking()
            .OrderBy(o => o.SortOrder)
            .ThenBy(o => o.Name)
            .ToListAsync();
        return View(offices);
    }

    [HttpGet]
    public IActionResult Create() => View(new OfficeFormViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(OfficeFormViewModel model)
    {
        if (ModelState.IsValid && await NameTakenAsync(model.Name, exceptId: 0))
        {
            ModelState.AddModelError(nameof(model.Name), DuplicateNameMessage);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var office = new Office { IsActive = true };
        model.ApplyTo(office);
        _db.Offices.Add(office);

        if (!await TrySaveAsync())
        {
            return View(model);
        }

        TempData["StatusMessage"] = string.Format(CreatedMessage, office.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var office = await _db.Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id);
        if (office is null)
        {
            return NotFound();
        }

        return View(OfficeFormViewModel.From(office));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, OfficeFormViewModel model)
    {
        var office = await _db.Offices.SingleOrDefaultAsync(o => o.Id == id);
        if (office is null)
        {
            return NotFound();
        }

        if (ModelState.IsValid && await NameTakenAsync(model.Name, exceptId: id))
        {
            ModelState.AddModelError(nameof(model.Name), DuplicateNameMessage);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        model.ApplyTo(office);

        if (!await TrySaveAsync())
        {
            return View(model);
        }

        TempData["StatusMessage"] = string.Format(UpdatedMessage, office.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/Admin/Offices/{id:int}/Pin")]
    public async Task<IActionResult> Pin([FromRoute] int id)
    {
        var office = await _db.Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id);
        if (office is null)
        {
            return NotFound();
        }

        return View(new OfficePinViewModel
        {
            OfficeId = office.Id,
            OfficeName = office.Name,
            Latitude = office.Latitude,
            Longitude = office.Longitude
        });
    }

    [HttpPost("/Admin/Offices/{id:int}/Pin"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Pin([FromRoute] int id, OfficePinViewModel model)
    {
        var office = await _db.Offices.SingleOrDefaultAsync(o => o.Id == id);
        if (office is null)
        {
            return NotFound();
        }

        model.OfficeId = office.Id;
        model.OfficeName = office.Name;
        if (!ModelState.IsValid)
        {
            // Keep the map at the saved pin; inputs retain attempted values through ModelState.
            model.Latitude = office.Latitude;
            model.Longitude = office.Longitude;
            return View(model);
        }

        office.Latitude = model.Latitude;
        office.Longitude = model.Longitude;
        await _db.SaveChangesAsync();
        await _broadcast.InvalidateBoardAsync();

        TempData["StatusMessage"] = string.Format(UpdatedMessage, office.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Deactivate(int id) => SetActiveAsync(id, false, DeactivatedMessage);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Reactivate(int id) => SetActiveAsync(id, true, ReactivatedMessage);

    private async Task<IActionResult> SetActiveAsync(int id, bool isActive, string messageFormat)
    {
        var office = await _db.Offices.SingleOrDefaultAsync(o => o.Id == id);
        if (office is null)
        {
            return NotFound();
        }

        office.IsActive = isActive;
        await _db.SaveChangesAsync();
        await _broadcast.InvalidateBoardAsync();

        TempData["StatusMessage"] = string.Format(messageFormat, office.Name);
        return RedirectToAction(nameof(Index));
    }

    private Task<bool> NameTakenAsync(string name, int exceptId)
    {
        var trimmed = name.Trim();
        return _db.Offices.AnyAsync(o => o.Name == trimmed && o.Id != exceptId);
    }

    // Catches a duplicate name saved by another admin after our pre-check.
    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
            await _broadcast.InvalidateBoardAsync();
            return true;
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            ModelState.AddModelError(nameof(OfficeFormViewModel.Name), DuplicateNameMessage);
            return false;
        }
    }
}
