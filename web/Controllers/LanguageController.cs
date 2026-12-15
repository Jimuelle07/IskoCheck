using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace IskoCheck.Web.Controllers;

public class LanguageController : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Set(string culture, string? returnUrl)
    {
        if (culture is not ("en" or "fil"))
            return BadRequest();

        CultureCookie.Append(HttpContext, culture);

        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }
}
