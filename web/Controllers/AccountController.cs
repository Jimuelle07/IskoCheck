using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Account;

namespace IskoCheck.Web.Controllers;

public class AccountController : Controller
{
    private const string InvalidLoginMessage = "Invalid email or password.";
    private const string LockedOutMessage = "Too many failed attempts. Try again in a few minutes.";
    private const string PasswordChangedMessage = "Your password has been changed.";

    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IStringLocalizer<AccountController> _localizer;

    public AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, IStringLocalizer<AccountController> localizer)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _localizer = localizer;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userManager.FindByEmailAsync(model.Email);

        // Refuse inactive accounts before checking the password, so they never get a session
        // or a failed-attempt increment. The generic message hides whether the email exists.
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, _localizer[InvalidLoginMessage].Value);
            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(user, model.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            return await RedirectToLocal(model.ReturnUrl, user);
        }

        ModelState.AddModelError(string.Empty, _localizer[result.IsLockedOut ? LockedOutMessage : InvalidLoginMessage].Value);
        return View(model);
    }

    // Opening /Account/Logout directly shows a confirm (or "signed out") page; signing out stays POST-only.
    [HttpGet, ActionName(nameof(Logout))]
    public IActionResult ConfirmLogout() => View(nameof(Logout));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(BoardController.Index), "Board");
    }

    [HttpGet]
    public IActionResult AccessDenied(string? returnUrl = null)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    [HttpGet, Authorize]
    public IActionResult ChangePassword()
    {
        return View(new ChangePasswordViewModel());
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Sign out deactivated users so an old cookie cannot keep them acting.
        var user = await _userManager.GetUserAsync(User);
        if (user is null || !user.IsActive)
        {
            await _signInManager.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }

        var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }

        // The security stamp changed, so reissue the cookie to keep this session valid.
        await _signInManager.RefreshSignInAsync(user);
        TempData["StatusMessage"] = _localizer[PasswordChangedMessage].Value;
        return RedirectToAction(nameof(ChangePassword));
    }

    private async Task<IActionResult> RedirectToLocal(string? returnUrl, ApplicationUser user)
    {
        if (Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl!);

        if (await _userManager.IsInRoleAsync(user, Roles.Admin))
            return LocalRedirect("/Admin/Status");

        if (await _userManager.IsInRoleAsync(user, Roles.OfficeRep))
            return LocalRedirect("/Rep");

        return RedirectToAction(nameof(BoardController.Index), "Board");
    }
}
