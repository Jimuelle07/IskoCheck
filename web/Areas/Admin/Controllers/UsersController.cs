using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Admin;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
public class UsersController : Controller
{
    private const string DuplicateEmailMessage = "An account with this email already exists.";
    private const string CreatedMessage = "Rep account created for {0}.";
    private const string DeactivatedMessage = "{0} has been deactivated.";
    private const string ReactivatedMessage = "{0} has been reactivated.";
    private const string SelfDeactivateMessage = "You cannot deactivate your own account.";
    private const string WindowsUpdatedMessage = "Windows updated for {0}.";
    private const string UnavailableWindowMessage = "One or more selected windows are no longer available. Review the list and try again.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;
    private readonly IStringLocalizer<UsersController> _localizer;

    public UsersController(UserManager<ApplicationUser> userManager, AppDbContext db, IStringLocalizer<UsersController> localizer)
    {
        _userManager = userManager;
        _db = db;
        _localizer = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var users = await _db.Users
            .OrderBy(u => u.Email)
            .Select(u => new { u.Id, u.Email, u.IsActive })
            .ToListAsync();

        var userRoles = await (
            from ur in _db.UserRoles
            join r in _db.Roles on ur.RoleId equals r.Id
            select new { ur.UserId, r.Name })
            .ToListAsync();

        var rolesByUser = userRoles
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Name!).OrderBy(n => n).ToList());

        var assignments = await _db.RepWindowAssignments
            .OrderBy(a => a.ServiceWindow!.Office!.SortOrder)
            .ThenBy(a => a.ServiceWindow!.SortOrder)
            .Select(a => new { a.UserId, Office = a.ServiceWindow!.Office!.Name, Window = a.ServiceWindow.Name })
            .ToListAsync();

        var windowsByUser = assignments
            .GroupBy(a => a.UserId)
            .ToDictionary(g => g.Key, g => g.Select(a => $"{a.Office} · {a.Window}").ToList());

        var model = users
            .Select(u =>
            {
                var roles = rolesByUser.GetValueOrDefault(u.Id) ?? new List<string>();
                return new UserListItemViewModel
                {
                    Id = u.Id,
                    Email = u.Email ?? string.Empty,
                    Roles = roles.Count > 0 ? string.Join(", ", roles) : "—",
                    IsOfficeRep = roles.Contains(Roles.OfficeRep),
                    IsActive = u.IsActive,
                    Windows = windowsByUser.GetValueOrDefault(u.Id) ?? new List<string>()
                };
            })
            .ToList();

        ViewData["CurrentUserId"] = _userManager.GetUserId(User);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var model = new CreateRepViewModel
        {
            AvailableWindows = await LoadWindowGroupsAsync(heldIds: [], selectedIds: [])
        };
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateRepViewModel model)
    {
        var windowIds = model.WindowIds.Distinct().ToList();
        model.AvailableWindows = await LoadWindowGroupsAsync(heldIds: [], selectedIds: windowIds);
        if (!AllOffered(model.AvailableWindows, windowIds))
        {
            ModelState.AddModelError(nameof(model.WindowIds), _localizer[UnavailableWindowMessage].Value);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Identity's RequireUniqueEmail defaults to false, so this check is the duplicate rule.
        if (await _userManager.FindByEmailAsync(model.Email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email), _localizer[DuplicateEmailMessage].Value);
            return View(model);
        }

        // The user store shares this scoped AppDbContext, so the user, the role and the window
        // assignments commit together; an uncommitted transaction rolls back on dispose.
        await using var tx = await _db.Database.BeginTransactionAsync();

        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email,
            EmailConfirmed = true,
            IsActive = true
        };

        var result = await _userManager.CreateAsync(user, model.Password);
        if (result.Succeeded)
        {
            result = await _userManager.AddToRoleAsync(user, Roles.OfficeRep);
        }

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }

        _db.RepWindowAssignments.AddRange(windowIds.Select(wid =>
            new RepWindowAssignment { UserId = user.Id, ServiceWindowId = wid }));
        await _db.SaveChangesAsync();

        await tx.CommitAsync();
        TempData["StatusMessage"] = _localizer[CreatedMessage, user.Email!].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Windows(string id)
    {
        var user = await FindRepAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var heldIds = await _db.RepWindowAssignments
            .Where(a => a.UserId == user.Id)
            .Select(a => a.ServiceWindowId)
            .ToListAsync();

        var model = new EditWindowsViewModel
        {
            Email = user.Email ?? string.Empty,
            WindowIds = heldIds,
            AvailableWindows = await LoadWindowGroupsAsync(heldIds, heldIds)
        };
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Windows(string id, EditWindowsViewModel model)
    {
        var user = await FindRepAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var existing = await _db.RepWindowAssignments.Where(a => a.UserId == user.Id).ToListAsync();
        var heldIds = existing.Select(a => a.ServiceWindowId).ToList();
        var windowIds = model.WindowIds.Distinct().ToList();

        model.Email = user.Email ?? string.Empty;
        model.AvailableWindows = await LoadWindowGroupsAsync(heldIds, windowIds);
        if (!AllOffered(model.AvailableWindows, windowIds))
        {
            ModelState.AddModelError(nameof(model.WindowIds), _localizer[UnavailableWindowMessage].Value);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Touch only the difference so an unchanged (UserId, ServiceWindowId) pair is never re-inserted.
        _db.RepWindowAssignments.RemoveRange(existing.Where(a => !windowIds.Contains(a.ServiceWindowId)));
        _db.RepWindowAssignments.AddRange(windowIds
            .Where(wid => !heldIds.Contains(wid))
            .Select(wid => new RepWindowAssignment { UserId = user.Id, ServiceWindowId = wid }));
        await _db.SaveChangesAsync();

        TempData["StatusMessage"] = _localizer[WindowsUpdatedMessage, user.Email!].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (user.Id == _userManager.GetUserId(User))
        {
            TempData["ErrorMessage"] = _localizer[SelfDeactivateMessage].Value;
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = false;
        // Saves the user and invalidates their existing sign-in cookies at the next stamp validation.
        var result = await _userManager.UpdateSecurityStampAsync(user);
        SetResultMessage(result, _localizer[DeactivatedMessage, user.Email!].Value);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reactivate(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        user.IsActive = true;
        var result = await _userManager.UpdateAsync(user);
        SetResultMessage(result, _localizer[ReactivatedMessage, user.Email!].Value);
        return RedirectToAction(nameof(Index));
    }

    // Window assignments belong to reps only; any other id is treated as not found.
    private async Task<ApplicationUser?> FindRepAsync(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        return user is not null && await _userManager.IsInRoleAsync(user, Roles.OfficeRep) ? user : null;
    }

    // Active windows of active offices, grouped by office. Windows in heldIds are listed even when
    // inactive so that saving the form never drops an existing assignment the admin cannot see.
    private async Task<List<WindowPickerGroup>> LoadWindowGroupsAsync(List<int> heldIds, List<int> selectedIds)
    {
        var windows = await _db.ServiceWindows
            .Where(w => (w.IsActive && w.Office!.IsActive) || heldIds.Contains(w.Id))
            .OrderBy(w => w.Office!.SortOrder)
            .ThenBy(w => w.Office!.Name)
            .ThenBy(w => w.SortOrder)
            .ThenBy(w => w.Name)
            .Select(w => new
            {
                w.Id,
                w.Name,
                w.OfficeId,
                OfficeName = w.Office!.Name,
                IsInactive = !w.IsActive || !w.Office!.IsActive
            })
            .ToListAsync();

        return windows
            .GroupBy(w => new { w.OfficeId, w.OfficeName })
            .Select(g => new WindowPickerGroup
            {
                OfficeName = g.Key.OfficeName,
                Windows = g.Select(w => new WindowPickerOption
                {
                    Id = w.Id,
                    Name = w.Name,
                    IsInactive = w.IsInactive,
                    Selected = selectedIds.Contains(w.Id)
                }).ToList()
            })
            .ToList();
    }

    // Rejects posted ids the picker did not offer (deleted, deactivated or forged).
    private static bool AllOffered(List<WindowPickerGroup> groups, List<int> windowIds)
    {
        var offered = groups.SelectMany(g => g.Windows).Select(w => w.Id).ToHashSet();
        return windowIds.All(offered.Contains);
    }

    private void SetResultMessage(IdentityResult result, string successMessage)
    {
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = successMessage;
        }
        else
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
        }
    }
}
