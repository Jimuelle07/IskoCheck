using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;

namespace IskoCheck.Web.Areas.Rep.Controllers;

[Area("Rep")]
[Route("Rep")]
[Authorize(Roles = Roles.OfficeRep)]
public class StatusController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;

    public StatusController(UserManager<ApplicationUser> userManager, AppDbContext db)
    {
        _userManager = userManager;
        _db = db;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var user = await _userManager.GetUserAsync(User);

        // An inactive rep is refused on the very next request (D4), even
        // if their login cookie is still valid.
        if (user is null || !user.IsActive)
        {
            return Forbid();
        }

        var cards = await _db.RepWindowAssignments
            .AsNoTracking()
            .Where(a => a.UserId == user.Id
                     && a.ServiceWindow!.IsActive
                     && a.ServiceWindow.Office!.IsActive)
            .OrderBy(a => a.ServiceWindow!.Office!.SortOrder)
            .ThenBy(a => a.ServiceWindow!.SortOrder)
            .Select(a => new RepWindowCardViewModel
            {
                WindowId = a.ServiceWindow!.Id,
                WindowName = a.ServiceWindow.Name,
                OfficeName = a.ServiceWindow.Office!.Name
            })
            .ToListAsync();

        return View(cards);
    }
}