using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;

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

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;

    public UsersController(UserManager<ApplicationUser> userManager, AppDbContext db)
    {
        _userManager = userManager;
        _db = db;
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
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Name).OrderBy(n => n)));

        var model = users
            .Select(u => new UserListItemViewModel
            {
                Id = u.Id,
                Email = u.Email ?? string.Empty,
                Roles = rolesByUser.TryGetValue(u.Id, out var roles) ? roles : "—",
                IsActive = u.IsActive
            })
            .ToList();

        ViewData["CurrentUserId"] = _userManager.GetUserId(User);
        return View(model);
    }

    [HttpGet]
    public IActionResult Create()
    {
        return View(new CreateRepViewModel());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateRepViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Identity's RequireUniqueEmail defaults to false, so this check is the duplicate rule.
        if (await _userManager.FindByEmailAsync(model.Email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email), DuplicateEmailMessage);
            return View(model);
        }

        // The user store shares this scoped AppDbContext, so creating the user and adding the role
        // commit together; an uncommitted transaction rolls back on dispose.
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

        await tx.CommitAsync();
        TempData["StatusMessage"] = string.Format(CreatedMessage, user.Email);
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
            TempData["ErrorMessage"] = SelfDeactivateMessage;
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = false;
        // Saves the user and invalidates their existing sign-in cookies at the next stamp validation.
        var result = await _userManager.UpdateSecurityStampAsync(user);
        SetResultMessage(result, DeactivatedMessage, user.Email);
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
        SetResultMessage(result, ReactivatedMessage, user.Email);
        return RedirectToAction(nameof(Index));
    }

    private void SetResultMessage(IdentityResult result, string successFormat, string? email)
    {
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = string.Format(successFormat, email);
        }
        else
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
        }
    }
}
