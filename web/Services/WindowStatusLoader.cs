using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels.Shared;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Services;

public sealed record ResolvedWindow(ServiceWindow Window, WindowStatusView Status);

public sealed record StatusSnapshot(IReadOnlyList<ResolvedWindow> Windows, SuspensionBannerView? Banner, string DefaultOfficeHours);

/// <summary>
/// Loads every active window of every active office in a fixed number of queries and resolves each
/// one with <see cref="StatusResolver"/>. The board and the map both read from here, so a pin can
/// never disagree with a card (FR-017).
/// </summary>
public class WindowStatusLoader(AppDbContext db, StatusResolver resolver, ClockService clock, TimeProvider time)
{
    private const int SettingsId = 1;

    private static readonly SystemSettings DefaultSettings = new()
    {
        Id = SettingsId,
        StalenessThresholdMinutes = 240,
        ServiceHoursStart = new TimeOnly(8, 0),
        ServiceHoursEnd = new TimeOnly(17, 0)
    };

    public async Task<StatusSnapshot> LoadAsync()
    {
        var windows = await db.ServiceWindows.AsNoTracking()
            .Include(w => w.Office)
            .Where(w => w.IsActive && w.Office!.IsActive)
            .OrderBy(w => w.Office!.SortOrder).ThenBy(w => w.Office!.Name)
            .ThenBy(w => w.SortOrder).ThenBy(w => w.Name)
            .ToListAsync();

        return await LoadAsync(windows);
    }

    // Callers with an inventory already loaded pass only public-board-eligible windows.
    public async Task<StatusSnapshot> LoadAsync(IReadOnlyList<ServiceWindow> windows)
    {
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var today = clock.Today();

        var windowIds = windows.Select(w => w.Id).ToList();

        var latestPosts = (await db.OfficeStatuses.AsNoTracking()
            .Where(s => windowIds.Contains(s.ServiceWindowId))
            .Where(s => !db.OfficeStatuses.Any(n =>
                n.ServiceWindowId == s.ServiceWindowId
                && (n.PostedAtUtc > s.PostedAtUtc
                    || (n.PostedAtUtc == s.PostedAtUtc && n.Id > s.Id))))
            .ToListAsync())
            .ToDictionary(s => s.ServiceWindowId);

        var latestReports = (await db.QueueReports.AsNoTracking()
            .Where(r => windowIds.Contains(r.ServiceWindowId))
            .Where(r => !db.QueueReports.Any(n =>
                n.ServiceWindowId == r.ServiceWindowId
                && (n.CreatedAtUtc > r.CreatedAtUtc
                    || (n.CreatedAtUtc == r.CreatedAtUtc && n.Id > r.Id))))
            .ToListAsync())
            .ToDictionary(r => r.ServiceWindowId);

        var reportCounts = await db.QueueReports.AsNoTracking()
            .Where(r => windowIds.Contains(r.ServiceWindowId) && r.ServiceDate == today)
            .GroupBy(r => r.ServiceWindowId)
            .Select(g => new { WindowId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.WindowId, x => x.Count);

        var active = await db.Suspensions.AsNoTracking().ActiveAt(nowUtc).FirstOrDefaultAsync();

        var settings = await db.SystemSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == SettingsId) ?? DefaultSettings;

        var resolved = windows.Select(w => new ResolvedWindow(w, resolver.Resolve(
            w,
            latestPosts.GetValueOrDefault(w.Id),
            active,
            latestReports.GetValueOrDefault(w.Id),
            reportCounts.GetValueOrDefault(w.Id),
            nowUtc,
            settings))).ToList();

        // Resolve the banner on its own so it still shows when there are no windows.
        var banner = active is null
            ? null
            : resolver.Resolve(new ServiceWindow(), null, active, null, 0, nowUtc, settings).SuspensionBanner;

        return new StatusSnapshot(resolved, banner, settings.DefaultOfficeHours);
    }
}

public static class SuspensionQueries
{
    /// <summary>
    /// Suspensions active at <paramref name="nowUtc"/> (start inclusive, end exclusive), newest
    /// publication first, so <c>FirstOrDefaultAsync</c> gives the one that applies (F-003).
    /// </summary>
    public static IQueryable<Suspension> ActiveAt(this IQueryable<Suspension> suspensions, DateTime nowUtc) =>
        suspensions
            .Where(s => s.StartsAtUtc <= nowUtc && s.EndsAtUtc > nowUtc)
            .OrderByDescending(s => s.PublishedAtUtc)
            .ThenByDescending(s => s.Id);
}
