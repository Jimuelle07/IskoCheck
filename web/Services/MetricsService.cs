using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Services;

public sealed record OfficePostDays(int OfficeId, int PostDays, int Weekdays)
{
    public double Ratio => (double)PostDays / Weekdays;
}

public sealed record DecisionCounts(int Went, int DidNotGo, int WentLater)
{
    public int Total => Went + DidNotGo + WentLater;
    public int Changed => DidNotGo + WentLater;
    public double? ChangedShare => Total == 0 ? null : (double)Changed / Total;
}

public sealed record WeeklyMetrics(
    DateOnly WeekStart,
    DateOnly WeekEnd,
    int PreTripDecisionCount,
    int CheckDayCount,
    IReadOnlyList<OfficePostDays> OfficePostDays,
    double? MedianStatusAgeMinutes,
    DecisionCounts Decisions);

public class MetricsService(AppDbContext db, ClockService clock)
{
    private const int WeekdaysPerWeek = 5;
    private static readonly SystemSettings DefaultSettings = new()
    {
        Id = 1,
        StalenessThresholdMinutes = 240,
        ServiceHoursStart = new TimeOnly(8, 0),
        ServiceHoursEnd = new TimeOnly(17, 0)
    };

    /// <summary>Reads a complete Monday–Sunday week, excluding admin status posts; other ranges throw ArgumentException.</summary>
    public async Task<WeeklyMetrics> LoadAsync(
        DateOnly weekStart, DateOnly weekEnd, CancellationToken cancellationToken = default)
    {
        ValidateWeek(weekStart, weekEnd);
        var events = await db.UsageEvents.AsNoTracking()
            .Where(e => e.ServiceDate >= weekStart && e.ServiceDate <= weekEnd)
            .Where(e => e.Type == UsageEventType.BoardViewed || e.Type == UsageEventType.MapViewed
                || e.Type == UsageEventType.WindowViewed || e.Type == UsageEventType.DecisionReported)
            .Select(e => new UsageEvent
            {
                Type = e.Type, Value = e.Value, DeviceHash = e.DeviceHash, ServiceDate = e.ServiceDate
            }).ToListAsync(cancellationToken);
        var adminUserIds =
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where role.Name == Roles.Admin
            select userRole.UserId;
        var statuses = await db.OfficeStatuses.AsNoTracking()
            .Where(s => s.ServiceDate >= weekStart && s.ServiceDate <= weekEnd)
            .Where(s => !adminUserIds.Contains(s.PostedByUserId))
            .Select(s => new OfficeStatus
            {
                ServiceWindowId = s.ServiceWindowId, ServiceDate = s.ServiceDate, PostedAtUtc = s.PostedAtUtc
            }).ToListAsync(cancellationToken);
        // FR-015 says each window; soft deactivation must not erase historical metrics.
        var windows = await db.ServiceWindows.AsNoTracking()
            .Select(w => new ServiceWindow { Id = w.Id, OfficeId = w.OfficeId })
            .ToListAsync(cancellationToken);
        var officeIds = await db.Offices.AsNoTracking().Select(o => o.Id).ToListAsync(cancellationToken);
        var settings = await db.SystemSettings.AsNoTracking().Where(s => s.Id == 1)
            .Select(s => new SystemSettings
            {
                ServiceHoursStart = s.ServiceHoursStart, ServiceHoursEnd = s.ServiceHoursEnd
            }).SingleOrDefaultAsync(cancellationToken) ?? DefaultSettings;

        return Compute(events, statuses, windows, officeIds, settings, weekStart, weekEnd, clock);
    }

    /// <summary>Pure arithmetic over stored Manila service dates and explicit service hours.</summary>
    public static WeeklyMetrics Compute(
        IReadOnlyList<UsageEvent> events,
        IReadOnlyList<OfficeStatus> statuses,
        IReadOnlyList<ServiceWindow> windows,
        IReadOnlyList<int> officeIds,
        SystemSettings settings,
        DateOnly weekStart,
        DateOnly weekEnd,
        ClockService clock)
    {
        ValidateWeek(weekStart, weekEnd);
        var weekEvents = events.Where(e => e.ServiceDate >= weekStart && e.ServiceDate <= weekEnd).ToList();
        var decisions = ComputeDecisionsChanged(weekEvents);
        var checkDays = weekEvents
            .Where(e => e.Type is UsageEventType.BoardViewed or UsageEventType.MapViewed or UsageEventType.WindowViewed)
            .Select(e => (e.DeviceHash, e.ServiceDate)).Distinct().Count();
        var weekStatuses = statuses.Where(s => s.ServiceDate >= weekStart && s.ServiceDate <= weekEnd).ToList();

        return new WeeklyMetrics(weekStart, weekEnd, decisions.Changed, checkDays,
            ComputeOfficePostDays(weekStatuses, windows, officeIds),
            ComputeMedianStatusAge(weekStatuses, windows, settings, weekStart, clock), decisions);
    }

    public static DecisionCounts ComputeDecisionsChanged(IEnumerable<UsageEvent> events)
    {
        var went = 0;
        var didNotGo = 0;
        var wentLater = 0;
        foreach (var row in events.Where(e => e.Type == UsageEventType.DecisionReported))
        {
            switch (row.Value)
            {
                case "Went": went++; break;
                case "DidNotGo": didNotGo++; break;
                case "WentLater": wentLater++; break;
            }
        }
        return new DecisionCounts(went, didNotGo, wentLater);
    }

    private static IReadOnlyList<OfficePostDays> ComputeOfficePostDays(
        IReadOnlyList<OfficeStatus> statuses, IReadOnlyList<ServiceWindow> windows, IReadOnlyList<int> officeIds)
    {
        var officeByWindow = windows.ToDictionary(w => w.Id, w => w.OfficeId);
        var daysByOffice = statuses
            .Where(s => s.ServiceDate.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
                && officeByWindow.ContainsKey(s.ServiceWindowId))
            .GroupBy(s => officeByWindow[s.ServiceWindowId])
            .ToDictionary(g => g.Key, g => g.Select(s => s.ServiceDate).Distinct().Count());
        return officeIds.Select(id => new OfficePostDays(id, daysByOffice.GetValueOrDefault(id), WeekdaysPerWeek)).ToList();
    }

    private static double? ComputeMedianStatusAge(
        IReadOnlyList<OfficeStatus> statuses, IReadOnlyList<ServiceWindow> windows,
        SystemSettings settings, DateOnly weekStart, ClockService clock)
    {
        var postsByWindowDay = statuses.ToLookup(s => (s.ServiceWindowId, s.ServiceDate));
        var ages = new List<double>();
        foreach (var window in windows)
        {
            for (var day = 0; day < WeekdaysPerWeek; day++)
            {
                var date = weekStart.AddDays(day);
                var posts = postsByWindowDay[(window.Id, date)].OrderBy(s => s.PostedAtUtc).ToArray();
                if (posts.Length == 0)
                    continue;
                var nextPost = 0;
                DateTime? latestPost = null;
                var end = clock.ToUtc(date.ToDateTime(settings.ServiceHoursEnd));
                // Ticks include the start and exclude the end of Manila service hours.
                for (var tick = clock.ToUtc(date.ToDateTime(settings.ServiceHoursStart)); tick < end; tick = tick.AddMinutes(15))
                {
                    while (nextPost < posts.Length && posts[nextPost].PostedAtUtc <= tick)
                        latestPost = posts[nextPost++].PostedAtUtc;
                    if (latestPost.HasValue)
                        ages.Add((tick - latestPost.Value).TotalMinutes);
                }
            }
        }
        if (ages.Count == 0)
            return null;
        ages.Sort();
        var middle = ages.Count / 2;
        return ages.Count % 2 == 0 ? (ages[middle - 1] + ages[middle]) / 2 : ages[middle];
    }

    private static void ValidateWeek(DateOnly weekStart, DateOnly weekEnd)
    {
        if (weekStart.DayOfWeek != DayOfWeek.Monday)
            throw new ArgumentException("Week start must be a Monday.", nameof(weekStart));
        if (weekEnd.DayNumber - weekStart.DayNumber != 6)
            throw new ArgumentException("Week end must be the Sunday six days after week start.", nameof(weekEnd));
    }
}
