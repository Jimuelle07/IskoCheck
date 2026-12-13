using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IskoCheck.Web.Services;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
[Route("Student")]
public class StudentController(StudentAuthOptions studentAuth) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? returnUrl)
    {
        var safeReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl! : "/";
        ViewData["ReturnUrl"] = safeReturnUrl;
        ViewData["GoogleEnabled"] = studentAuth.GoogleEnabled;
        ViewData["SignedIn"] = (await HttpContext.AuthenticateAsync("Student")).Succeeded;
        return View();
    }

    [HttpGet("SignIn")]
    public IActionResult SignIn(string? returnUrl)
    {
        if (!studentAuth.GoogleEnabled)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var redirectUri = Url.IsLocalUrl(returnUrl) ? returnUrl! : "/";
        return Challenge(new AuthenticationProperties { RedirectUri = redirectUri }, "Google");
    }

    [HttpPost("SignOut"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SignOut(string? returnUrl)
    {
        await HttpContext.SignOutAsync("Student");
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }
}
