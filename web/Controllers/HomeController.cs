using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.Controllers;

public class HomeController : Controller
{
    [HttpGet("/Privacy")]
    public IActionResult Privacy() => View();

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }

    // Re-executed by UseStatusCodePagesWithReExecute for any method, so no [HttpGet].
    [Route("Home/Status/{code:int}")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Status(int code)
    {
        Response.StatusCode = code;
        return View(code);
    }
}
