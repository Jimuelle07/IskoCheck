using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using IskoCheck.Web.ViewModels;

namespace IskoCheck.Web.Controllers;

// Temporary public board: latest post per active window. M3-03 replaces the
// query below with StatusResolver (staleness, service day, suspensions).
[AllowAnonymous]
public class BoardController : Controller
{
    private readonly AppDbContext _db;

    public BoardController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var cards = await _db.ServiceWindows.AsNoTracking()
            .Where(w => w.IsActive && w.Office!.IsActive)
            .OrderBy(w => w.Office!.SortOrder).ThenBy(w => w.Office!.Name)
            .ThenBy(w => w.SortOrder).ThenBy(w => w.Name)
            .Select(w => new BoardCardViewModel
            {
                WindowId = w.Id,
                OfficeName = w.Office!.Name,
                WindowName = w.Name,
                LatestPost = _db.OfficeStatuses
                    .Where(s => s.ServiceWindowId == w.Id)
                    .OrderByDescending(s => s.PostedAtUtc).ThenByDescending(s => s.Id)
                    .Select(s => new BoardLatestPostViewModel
                    {
                        State = s.State,
                        Note = s.Note,
                        CutoffReached = s.CutoffReached,
                        RoleLabelSnapshot = s.RoleLabelSnapshot
                    })
                    .FirstOrDefault()
            })
            .ToListAsync();

        return View(cards);
    }
}
