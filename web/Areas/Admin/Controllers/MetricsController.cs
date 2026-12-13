using System.Globalization;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
public class MetricsController(AppDbContext db, ClockService clock, MetricsService metrics) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? weekStart, CancellationToken cancellationToken)
    {
        var monday = ResolveMonday(weekStart);
        var result = await metrics.LoadAsync(monday, monday.AddDays(6), cancellationToken);
        var officeNames = await db.Offices.AsNoTracking()
            .ToDictionaryAsync(o => o.Id, o => o.Name, cancellationToken);

        return View(new MetricsViewModel(result, officeNames));
    }

    private DateOnly ResolveMonday(string? value)
    {
        var parsed = DateOnly.TryParseExact(value, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date);

        if (!parsed || date.Year < 2000 || date.Year > 2100)
            date = clock.Today();

        return date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    }
}