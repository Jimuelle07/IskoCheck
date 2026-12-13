using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
[Route("Student")]
public class StudentController(IConfiguration configuration) : Controller
{
    [HttpGet("SignIn")]
    public IActionResult SignIn(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(configuration["Google:ClientId"])
            || string.IsNullOrWhiteSpace(configuration["Google:ClientSecret"]))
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
