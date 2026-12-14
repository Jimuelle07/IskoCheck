using System.Security.Cryptography;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Services;

public sealed record DemoResult(int Windows, int Open, int Limited, int Closed, int Unconfirmed, int Reports, int Confirmations, bool SuspensionActive);

public sealed record DemoCounts(int Statuses, int Reports, int Confirmations, DateTime? TyphoonEndsAtUtc);

// Fills the board with labelled fake posts and reports for demos; enabled only by Demo:Enabled.
public sealed class DemoDataService(AppDbContext db, TimeProvider time, ClockService clock, BroadcastCoalescer broadcast)
{
    public const string RoleLabel = "Demo data";

    // 'm' and 'o' are not hex digits, so this prefix never matches a real SHA-256 DeviceHash.
    public const string DeviceHashPrefix = "demo";
    // Marks the typhoon simulation's suspension; the resolver hides student reports while it is active.
    public const string TyphoonExternalIdPrefix = "demo-typhoon-";

    private const int DefaultStalenessMinutes = 240;

    private static readonly string[] OpenNotes =
        ["Serving walk-ins", "Short queue, serving all transactions", "All counters open"];

    private static readonly string[] LimitedNotes =
        ["1 of 3 counters open", "Serving priority lane only", "Reduced staff, longer waits", "Accepting only until 3:00 PM"];

    private static readonly string[] ClosedNotes =
        ["Closed for lunch break, back at 1:00 PM", "System maintenance, check back later", "Staff meeting, reopening this afternoon"];

    // Re-randomizes only while a demo is running (demo rows exist), as the poster who started it.
    // Returns null when there is nothing to refresh, so "Remove demo data" also stops the refresh.
    public async Task<DemoResult?> RefreshAsync(CancellationToken ct = default)
    {
        var posterId = await DemoStatuses().OrderByDescending(s => s.PostedAtUtc)
            .Select(s => s.PostedByUserId).FirstOrDefaultAsync(ct);
        return posterId is null ? null : await RandomizeAsync(posterId, ct);
    }

    public async Task<DemoResult> RandomizeAsync(string postedByUserId, CancellationToken ct = default)
    {
        var rng = Random.Shared;
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var today = clock.Today();
        var startOfToday = clock.ToUtc(today.ToDateTime(TimeOnly.MinValue));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await DeleteDemoRowsAsync(ct);

        var windows = await db.ServiceWindows.AsNoTracking()
            .Where(w => w.IsActive && w.Office!.IsActive)
            .Select(w => new { w.Id, w.OfficeId })
            .ToListAsync(ct);

        var threshold = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Id == 1)
            .Select(s => (int?)s.StalenessThresholdMinutes)
            .SingleOrDefaultAsync(ct) ?? DefaultStalenessMinutes;
        var maxAge = Math.Min(90, threshold - 5);
        var minAge = Math.Min(2, maxAge);
        var maxReportAge = Math.Min(60, maxAge);

        DateTime MinutesAgo(int minutes)
        {
            var at = nowUtc.AddMinutes(-minutes);
            return at < startOfToday ? startOfToday : at;
        }

        int open = 0, limited = 0, closed = 0, unconfirmed = 0, reports = 0, confirmations = 0;
        var unconfirmedCount = windows.Count >= 5 ? Math.Max(1, (int)Math.Round(windows.Count * 0.08, MidpointRounding.AwayFromZero)) : 0;
        var unconfirmedWindows = windows.Select(w => w.Id).OrderBy(_ => rng.Next()).Take(unconfirmedCount).ToHashSet();
        foreach (var id in windows.Select(w => w.Id))
        {
            if (unconfirmedWindows.Contains(id))
            {
                unconfirmed++;
                if (rng.Next(2) == 0) continue;

                var yesterday = today.AddDays(-1);
                var yesterdayAt = clock.ToUtc(yesterday.ToDateTime(new TimeOnly(rng.Next(15, 19), rng.Next(60))));
                db.OfficeStatuses.Add(new OfficeStatus
                {
                    ServiceWindowId = id,
                    State = (WindowState)rng.Next(3),
                    PostedAtUtc = yesterdayAt,
                    ServiceDate = yesterday,
                    PostedByUserId = postedByUserId,
                    RoleLabelSnapshot = RoleLabel
                });
                continue;
            }

            var roll = rng.Next(100);
            var state = roll < 65 ? WindowState.Open : roll < 90 ? WindowState.Limited : WindowState.Closed;
            string? note;
            switch (state)
            {
                case WindowState.Open:
                    open++;
                    note = rng.Next(100) < 40 ? OpenNotes[rng.Next(OpenNotes.Length)] : null;
                    break;
                case WindowState.Limited:
                    limited++;
                    note = LimitedNotes[rng.Next(LimitedNotes.Length)];
                    break;
                default:
                    closed++;
                    note = ClosedNotes[rng.Next(ClosedNotes.Length)];
                    break;
            }

            db.OfficeStatuses.Add(new OfficeStatus
            {
                ServiceWindowId = id,
                State = state,
                Note = note,
                CutoffReached = state == WindowState.Limited && rng.Next(100) < 35,
                PostedAtUtc = MinutesAgo(rng.Next(minAge, maxAge + 1)),
                ServiceDate = today,
                PostedByUserId = postedByUserId,
                RoleLabelSnapshot = RoleLabel
            });

            if (state == WindowState.Closed || rng.Next(100) >= 75) continue;
            var count = rng.Next(1, 5);
            for (var i = 0; i < count; i++)
            {
                db.QueueReports.Add(new QueueReport
                {
                    ServiceWindowId = id,
                    Level = state == WindowState.Open ? OpenLevel(rng.Next(100)) : LimitedLevel(rng.Next(100)),
                    CreatedAtUtc = MinutesAgo(rng.Next(1, maxReportAge + 1)),
                    ServiceDate = today,
                    DeviceHash = NewDeviceHash()
                });
            }
            reports += count;
        }

        // Past days' "Did the previous report match?" answers provide sample confirmation data for the details page.
        foreach (var office in windows.GroupBy(w => w.OfficeId))
        {
            var officeWindows = office.ToList();
            var accuracy = 0.70 + rng.NextDouble() * 0.27;
            var count = rng.Next(6, 25);
            for (var i = 0; i < count; i++)
            {
                var serviceDate = today.AddDays(-rng.Next(1, 31));
                db.Confirmations.Add(new Confirmation
                {
                    ServiceWindowId = officeWindows[rng.Next(officeWindows.Count)].Id,
                    ServiceDate = serviceDate,
                    Matched = rng.NextDouble() < accuracy,
                    CreatedAtUtc = clock.ToUtc(serviceDate.ToDateTime(new TimeOnly(8, 0)).AddMinutes(rng.Next(0, 540))),
                    DeviceHash = NewDeviceHash()
                });
            }
            confirmations += count;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await broadcast.BoardChangedAsync(ct);

        var suspended = await db.Suspensions.AsNoTracking().ActiveAt(nowUtc).AnyAsync(ct);
        return new DemoResult(windows.Count, open, limited, closed, unconfirmed, reports, confirmations, suspended);
    }

    /// <summary>Sample announcement the demo links to, showing what a real suspension post looks like.</summary>
    public const string TyphoonSampleUrl = "https://www.facebook.com/share/p/1A7N9DFxGt/";

    public async Task<DateTime> StartTyphoonAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await DeleteDemoSuspensionsAsync(ct);
        var endsAt = now.AddHours(1);
        db.Suspensions.Add(new Suspension
        {
            SourceKind = SuspensionSource.Pup,
            Type = SuspensionType.ClassesAndWork,
            Title = "Typhoon simulation (demo): classes and work suspended",
            SourceUrl = TyphoonSampleUrl,
            StartsAtUtc = now,
            EndsAtUtc = endsAt,
            PublishedAtUtc = now,
            IngestedAtUtc = now,
            Origin = SuspensionOrigin.ManualEntry,
            ExternalId = TyphoonExternalIdPrefix + Guid.NewGuid().ToString("N")
        });
        await db.SaveChangesAsync(ct);
        await broadcast.SuspensionChangedAsync(ct);
        return endsAt;
    }

    public async Task<int> EndTyphoonAsync(CancellationToken ct = default)
    {
        var deleted = await DeleteDemoSuspensionsAsync(ct);
        if (deleted > 0) await broadcast.SuspensionChangedAsync(ct);
        return deleted;
    }

    public async Task<int> ClearAsync(CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var deleted = await DeleteDemoRowsAsync(ct);
        var suspensions = await DeleteDemoSuspensionsAsync(ct);
        await tx.CommitAsync(ct);
        await broadcast.BoardChangedAsync(ct);
        if (suspensions > 0) await broadcast.SuspensionChangedAsync(ct);
        return deleted + suspensions;
    }

    public async Task<DemoCounts> CountAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var activeTyphoon = await DemoSuspensions().Where(s => s.StartsAtUtc <= now && s.EndsAtUtc > now)
            .OrderByDescending(s => s.PublishedAtUtc).Select(s => (DateTime?)s.EndsAtUtc).FirstOrDefaultAsync(ct);
        return new DemoCounts(await DemoStatuses().CountAsync(ct), await DemoReports().CountAsync(ct),
            await DemoConfirmations().CountAsync(ct), activeTyphoon);
    }

    private async Task<int> DeleteDemoRowsAsync(CancellationToken ct) =>
        await DemoStatuses().ExecuteDeleteAsync(ct)
        + await DemoReports().ExecuteDeleteAsync(ct)
        + await DemoConfirmations().ExecuteDeleteAsync(ct);

    private IQueryable<Suspension> DemoSuspensions() =>
        db.Suspensions.Where(s => s.ExternalId.StartsWith("demo-"));

    private Task<int> DeleteDemoSuspensionsAsync(CancellationToken ct) =>
        DemoSuspensions().ExecuteDeleteAsync(ct);

    // Random suffix: unique per row, so the (window, service date, device) confirmation index cannot collide.
    private static string NewDeviceHash() => DeviceHashPrefix + RandomNumberGenerator.GetHexString(60, lowercase: true);

    private IQueryable<OfficeStatus> DemoStatuses() =>
        db.OfficeStatuses.Where(s => s.RoleLabelSnapshot == RoleLabel);

    private IQueryable<QueueReport> DemoReports() =>
        db.QueueReports.Where(r => r.DeviceHash.StartsWith(DeviceHashPrefix));

    private IQueryable<Confirmation> DemoConfirmations() =>
        db.Confirmations.Where(c => c.DeviceHash.StartsWith(DeviceHashPrefix));

    private static QueueLevel OpenLevel(int roll) =>
        roll < 60 ? QueueLevel.Short : roll < 95 ? QueueLevel.Moderate : QueueLevel.Long;

    private static QueueLevel LimitedLevel(int roll) =>
        roll < 40 ? QueueLevel.Moderate : roll < 85 ? QueueLevel.Long : QueueLevel.NotMoving;
}
