using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Data;
using Microsoft.AspNetCore.SignalR;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.Services;
using System.Security.Cryptography;
using System.Text;
using IskoCheck.Web.Models;
using Microsoft.Data.SqlClient;
using IskoCheck.Web.ViewModels.Admin;



namespace IskoCheck.Web.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Roles = Roles.Admin)]
    public class SuspensionsController : Controller
    {
        private const string InvalidUrlMessage = "Enter an absolute URL that starts with https://.";
        private const string EndBeforeStartMessage = "The end time must be later than the start time.";
        private const string DuplicateUrlMessage = "A suspension with this source URL already exists.";
        private const string CreatedMessage = "Suspension {0} has been added.";
        private readonly AppDbContext _db;

        private readonly TimeProvider _timeProvider;

        private readonly ClockService _clockService;

        private readonly IHubContext<StatusHub> _statusHub;
        public SuspensionsController(AppDbContext db, TimeProvider timeProvider, ClockService clockService, IHubContext<StatusHub> statusHub)
        {
            _db = db;
            _timeProvider = timeProvider;
            _statusHub = statusHub;
            _clockService = clockService;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {

            var suspensions = await _db.Suspensions.AsNoTracking()
                .OrderByDescending(s => s.PublishedAtUtc)
                .Select(s => new SuspensionRowViewModel
                {
                    SourceKind = s.SourceKind,
                    SourceUrl = s.SourceUrl,
                    Title = s.Title,
                    Type = s.Type,
                    StartsAtUtc = s.StartsAtUtc,
                    EndsAtUtc = s.EndsAtUtc,
                    PublishedAtUtc = s.PublishedAtUtc,
                    Origin = s.Origin
                })
                .ToListAsync();
            foreach (var row in suspensions) {
                row.StartsAtManila = _clockService.ToManila(row.StartsAtUtc);
                row.EndsAtManila = _clockService.ToManila(row.EndsAtUtc);
            }
                

            return View(suspensions);
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new SuspensionCreateViewModel());
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(SuspensionCreateViewModel model)
        {
            var sourceUrl = model.SourceUrl.Trim();

            if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri) || sourceUri.Scheme != Uri.UriSchemeHttps)
            {
                ModelState.AddModelError(nameof(model.SourceUrl), InvalidUrlMessage);
            }

            if (ModelState.IsValid && model.EndsAt <= model.StartsAt)
            {
                ModelState.AddModelError(nameof(model.EndsAt), EndBeforeStartMessage);
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var urlBytes = Encoding.UTF8.GetBytes(sourceUrl);
            var hashBytes = SHA256.HashData(urlBytes);
            var externalId = Convert.ToHexString(hashBytes);

            var startsUtc = _clockService.ToUtc(model.StartsAt);
            var endsUtc = _clockService.ToUtc(model.EndsAt);

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var suspension = new Suspension
            {
                SourceKind = model.SourceKind,
                Type = model.Type,
                Title = model.Title.Trim(),
                SourceUrl = sourceUrl,
                StartsAtUtc = startsUtc,
                EndsAtUtc = endsUtc,
                Origin = SuspensionOrigin.ManualEntry,
                IngestedAtUtc = nowUtc,
                PublishedAtUtc = nowUtc,
                ExternalId = externalId
            };

            _db.Suspensions.Add(suspension);
            
            if (!await TrySaveAsync())
            {
                return View(model);
            }

            await _statusHub.Clients.All.SendAsync("suspensionChanged");
            TempData["StatusMessage"] = string.Format(CreatedMessage, suspension.Title);        
            return RedirectToAction(nameof(Index));

        }

        private async Task<bool> TrySaveAsync()
        {
            try
            {
                await _db.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                ModelState.AddModelError(nameof(SuspensionCreateViewModel.SourceUrl), DuplicateUrlMessage);
                return false;
            }

        } 
    }
   
}
