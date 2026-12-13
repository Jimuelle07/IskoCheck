using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;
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

    // Fragment for live refresh: no layout and no usage logging.
    [HttpGet]
    [OutputCache(PolicyName = BroadcastCoalescer.BoardPolicy)]
    public async Task<IActionResult> Cards() =>
        new EtagFragmentResult(PartialView("_Cards", await LoadBoardAsync()));

    [HttpGet("/Board/Office/{id:int}")]
    [OutputCache(PolicyName = BroadcastCoalescer.BoardPolicy)]
    public async Task<IActionResult> Office(int id)
    {
        var office = await _db.Offices.AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == id && o.IsActive);
        if (office is null) return NotFound();

        var windows = await _db.ServiceWindows.AsNoTracking()
            .Include(w => w.Office)
            .Where(w => w.OfficeId == id && w.IsActive)
            .OrderBy(w => w.SortOrder).ThenBy(w => w.Name)
            .ToListAsync();
        var snapshot = await _loader.LoadAsync(windows);
        var cards = snapshot.Windows.Select(w => new BoardCardViewModel
        {
            WindowId = w.Window.Id,
            OfficeName = office.Name,
            WindowName = w.Window.Name,
            WindowDescription = WindowDescriptionText.ForPublic(w.Window.Description),
            OfficeHours = office.Hours ?? snapshot.DefaultOfficeHours,
            Status = w.Status
        }).ToList();
        return new EtagFragmentResult(PartialView("_OfficeWindows", cards));
    }

    private sealed class EtagFragmentResult(IActionResult fragment) : IActionResult
    {
        public async Task ExecuteResultAsync(ActionContext context)
        {
            var response = context.HttpContext.Response;
            var destination = response.Body;
            using var body = new MemoryStream();
            response.Body = body;
            try
            {
                await fragment.ExecuteResultAsync(context);
            }
            finally
            {
                response.Body = destination;
            }

            var etag = new EntityTagHeaderValue(
                $"\"{Convert.ToHexString(SHA256.HashData(body.GetBuffer().AsSpan(0, checked((int)body.Length))))}\"");
            response.GetTypedHeaders().ETag = etag;
            response.Headers.CacheControl = "no-cache";

            response.ContentLength = body.Length;
            body.Position = 0;
            await body.CopyToAsync(destination, context.HttpContext.RequestAborted);
        }
    }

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
                    WindowDescription = WindowDescriptionText.ForPublic(w.Window.Description),
                    OfficeHours = office.Hours ?? snapshot.DefaultOfficeHours,
                    Status = w.Status
                }).ToList())
            {
                Id = office.Id,
                Building = string.IsNullOrWhiteSpace(office.Building) ? null : office.Building.Trim(),
                Kind = office.Kind,
                HasMapPin = office.Latitude.HasValue && office.Longitude.HasValue
            }).ToList()
        };
    }
}