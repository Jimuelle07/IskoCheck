using System.Security.Cryptography;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Services;

public sealed record DemoResult(int Windows, int Open, int Limited, int Closed, int Reports, int Confirmations, bool SuspensionActive);

public sealed record DemoCounts(int Statuses, int Reports, int Confirmations);

// Fills the board with labelled fake posts and reports for demos; enabled only by Demo:Enabled.
public sealed class DemoDataService(AppDbContext db, TimeProvider time, ClockService clock, BroadcastCoalescer broadcast)
{
    public const string RoleLabel = "Demo data";

    // 'm' and 'o' are not hex digits, so this prefix never matches a real SHA-256 DeviceHash.
    public const string DeviceHashPrefix = "demo";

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

        int open = 0, limited = 0, closed = 0, reports = 0, confirmations = 0;
        foreach (var id in windows.Select(w => w.Id))
        {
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

        // Past days' "Was it right?" answers, at least ReliabilityService's minimum of five per office,
        // so office cards show a reliability percentage instead of "Not enough confirmations yet".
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
        return new DemoResult(windows.Count, open, limited, closed, reports, confirmations, suspended);
    }

    public async Task<int> ClearAsync(CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var deleted = await DeleteDemoRowsAsync(ct);
        await tx.CommitAsync(ct);
        await broadcast.BoardChangedAsync(ct);
        return deleted;
    }

    public async Task<DemoCounts> CountAsync(CancellationToken ct = default) =>
        new(await DemoStatuses().CountAsync(ct), await DemoReports().CountAsync(ct), await DemoConfirmations().CountAsync(ct));

    private async Task<int> DeleteDemoRowsAsync(CancellationToken ct) =>
        await DemoStatuses().ExecuteDeleteAsync(ct)
        + await DemoReports().ExecuteDeleteAsync(ct)
        + await DemoConfirmations().ExecuteDeleteAsync(ct);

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
