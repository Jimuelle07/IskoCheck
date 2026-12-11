using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using Microsoft.AspNetCore.OutputCaching;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Board;

namespace IskoCheck.Web.Controllers;

[AllowAnonymous]
public class BoardController : Controller
{
    private readonly AppDbContext _db;
    private readonly WindowStatusLoader _loader;
    private readonly ClockService _clock;
    private readonly TimeProvider _time;

    private readonly DeviceHasher _hasher;

    public BoardController(
        AppDbContext db,
        WindowStatusLoader loader,
        ClockService clock,
        TimeProvider time,
        DeviceHasher hasher)
    {
        _db = db;
        _loader = loader;
        _clock = clock;
        _time = time;
        _hasher = hasher;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var model = await LoadBoardAsync();

        _db.UsageEvents.Add(new UsageEvent
        {
            Type = UsageEventType.BoardViewed,
            DeviceHash = _hasher.Hash(HttpContext),
            ServiceDate = _clock.Today(),
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime
        });
        await _db.SaveChangesAsync();

        return View(model);
    }

    // Fragment for the live refresh: no layout, and never logs usage (it runs every 60 s).
    [HttpGet]
    [OutputCache(PolicyName = BroadcastCoalescer.BoardPolicy)]
    public async Task<IActionResult> Cards() => PartialView("_Cards", await LoadBoardAsync());

    private async Task<BoardViewModel> LoadBoardAsync()
    {
        var snapshot = await _loader.LoadAsync();
        var offices = await _db.Offices.AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .ToListAsync();
        var windowsByOffice = snapshot.Windows.ToLookup(w => w.Window.OfficeId);

        return new BoardViewModel
        {
            Banner = snapshot.Banner,
            OfficeGroups = offices.Select(office => new OfficeGroupViewModel(office.Name,
                windowsByOffice[office.Id].Select(w => new BoardCardViewModel
                {
                    WindowId = w.Window.Id,
                    OfficeName = office.Name,
                    WindowName = w.Window.Name,
                    WindowDescription = w.Window.Description,
                    Status = w.Status
                }).ToList())).ToList()
        };
    }
}