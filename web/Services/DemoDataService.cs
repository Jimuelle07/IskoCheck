using System.Security.Cryptography;
using System.Text;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Services;

public sealed record DemoDataResult(int Windows, int QueueReports, int Confirmations, DateTime FreshUntilUtc);

public sealed record DemoClearResult(int Statuses, int QueueReports, int Confirmations)
{
    public bool IsEmpty => Statuses == 0 && QueueReports == 0 && Confirmations == 0;
}

/// <summary>
/// Fills every active window with a randomized, realistic snapshot of an open service day so the
/// deployed board can be demonstrated. Demo rows are tagged so <see cref="ClearAsync"/> removes them
/// without touching real data: official posts belong to a dedicated poster account that cannot sign in,
/// and queue reports and confirmations use a fixed pool of device hashes that real (salted) hashes never match.
/// </summary>
public sealed class DemoDataService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    TimeProvider time,
    ClockService clock,
    BroadcastCoalescer broadcast,
    ILogger<DemoDataService> logger)
{
    public const string PosterEmail = "demo-poster@iskocheck.local";

    private const int DefaultThresholdMinutes = 240;

    public static readonly string[] DeviceHashes = Enumerable.Range(0, 64)
        .Select(i => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"iskocheck-demo-device-{i}"))))
        .ToArray();

    private static readonly string[] OpenNotes =
    [
        "Serving walk-ins", "Short line right now", "Accepting new requests",
        "Queue moving steadily", "Releasing documents today"
    ];

    private static readonly string[] LimitedNotes =
    [
        "One staff member on duty", "Releasing only, no new requests", "System slow, expect delays",
        "Priority numbers only", "Limited slots left today"
    ];

    private static readonly string[] ClosedNotes =
    [
        "Closed for the day", "Staff attending a university event",
        "Back on the next working day", "Offline for system maintenance"
    ];

    private enum OfficeMode { Normal, Busy, Closed }

    /// <summary>Replaces earlier demo rows with a fresh snapshot; null when there are no active windows.</summary>
    public async Task<DemoDataResult?> RandomizeAsync(CancellationToken ct = default)
    {
        var windows = await db.ServiceWindows.AsNoTracking()
            .Where(w => w.IsActive && w.Office!.IsActive)
            .ToListAsync(ct);
        if (windows.Count == 0) return null;

        var settings = await db.SystemSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == 1, ct);
        var threshold = settings?.StalenessThresholdMinutes ?? DefaultThresholdMinutes;
        var poster = await users.FindByEmailAsync(PosterEmail) ?? await CreatePosterAsync();

        var nowUtc = time.GetUtcNow().UtcDateTime;
        var today = clock.Today();
        var midnightUtc = clock.ToUtc(today.ToDateTime(TimeOnly.MinValue));
        var maxAgeSeconds = Math.Min(60, threshold / 2) * 60;
        DateTime RecentUtc()
        {
            var at = nowUtc - TimeSpan.FromSeconds(Random.Shared.Next(60, maxAgeSeconds + 1));
            return at < midnightUtc ? midnightUtc : at;
        }

        var statuses = new List<OfficeStatus>(windows.Count);
        var reports = new List<QueueReport>();
        var confirmations = new List<Confirmation>();
        foreach (var office in windows.GroupBy(w => w.OfficeId))
        {
            var mode = Pick((OfficeMode.Normal, 85), (OfficeMode.Busy, 8), (OfficeMode.Closed, 7));
            var closedNote = PickOne(ClosedNotes);
            foreach (var window in office)
            {
                var state = mode switch
                {
                    OfficeMode.Normal => Pick((WindowState.Open, 75), (WindowState.Limited, 18), (WindowState.Closed, 7)),
                    OfficeMode.Busy => Pick((WindowState.Open, 35), (WindowState.Limited, 55), (WindowState.Closed, 10)),
                    _ => WindowState.Closed
                };
                var note = mode == OfficeMode.Closed ? closedNote : state switch
                {
                    WindowState.Open => Chance(40) ? PickOne(OpenNotes) : null,
                    WindowState.Limited => Chance(70) ? PickOne(LimitedNotes) : null,
                    _ => Chance(60) ? PickOne(ClosedNotes) : null
                };
                statuses.Add(new OfficeStatus
                {
                    ServiceWindowId = window.Id,
                    State = state,
                    Note = note,
                    CutoffReached = state switch
                    {
                        WindowState.Limited => Chance(35),
                        WindowState.Open => Chance(3),
                        _ => false
                    },
                    PostedAtUtc = RecentUtc(),
                    ServiceDate = today,
                    PostedByUserId = poster.Id,
                    RoleLabelSnapshot = window.RoleLabel
                });

                if (state == WindowState.Closed || !Chance(70)) continue;
                var reportCount = Random.Shared.Next(1, 7);
                for (var k = 0; k < reportCount; k++)
                {
                    reports.Add(new QueueReport
                    {
                        ServiceWindowId = window.Id,
                        Level = state == WindowState.Open
                            ? Pick((QueueLevel.Short, 55), (QueueLevel.Moderate, 35), (QueueLevel.Long, 10))
                            : Pick((QueueLevel.Moderate, 35), (QueueLevel.Long, 45), (QueueLevel.NotMoving, 20)),
                        CreatedAtUtc = RecentUtc(),
                        ServiceDate = today,
                        DeviceHash = DeviceHashes[k]
                    });
                }
            }

            // At least five so ReliabilityService shows a percentage. Index i is unique within the office,
            // so the (window, service date, device) unique index cannot collide.
            var officeWindows = office.ToList();
            var accuracy = 0.70 + Random.Shared.NextDouble() * 0.27;
            var confirmationCount = Random.Shared.Next(6, 25);
            for (var i = 0; i < confirmationCount; i++)
            {
                var serviceDate = today.AddDays(-Random.Shared.Next(1, 31));
                confirmations.Add(new Confirmation
                {
                    ServiceWindowId = PickOne(officeWindows).Id,
                    ServiceDate = serviceDate,
                    Matched = Random.Shared.NextDouble() < accuracy,
                    CreatedAtUtc = clock.ToUtc(serviceDate.ToDateTime(new TimeOnly(8, 0)).AddMinutes(Random.Shared.Next(0, 540))),
                    DeviceHash = DeviceHashes[i]
                });
            }
        }

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Earlier demo rows would otherwise compete with (and sometimes outrank) the new snapshot.
            await DeleteDemoRowsAsync(poster.Id, ct);
            db.OfficeStatuses.AddRange(statuses);
            db.QueueReports.AddRange(reports);
            db.Confirmations.AddRange(confirmations);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await BroadcastAsync(ct);

        var staleAtUtc = statuses.Min(s => s.PostedAtUtc).AddMinutes(threshold);
        var nextMidnightUtc = clock.ToUtc(today.AddDays(1).ToDateTime(TimeOnly.MinValue));
        return new DemoDataResult(
            windows.Count, reports.Count, confirmations.Count,
            staleAtUtc < nextMidnightUtc ? staleAtUtc : nextMidnightUtc);
    }

    /// <summary>Removes every demo row and the demo poster account; real posts are untouched.</summary>
    public async Task<DemoClearResult> ClearAsync(CancellationToken ct = default)
    {
        var poster = await users.FindByEmailAsync(PosterEmail);
        var result = await DeleteDemoRowsAsync(poster?.Id, ct);
        if (poster is not null)
        {
            var deleted = await users.DeleteAsync(poster);
            if (!deleted.Succeeded)
                throw new InvalidOperationException($"Demo poster not deleted: {Describe(deleted)}");
        }
        if (!result.IsEmpty) await BroadcastAsync(ct);
        return result;
    }

    private async Task<DemoClearResult> DeleteDemoRowsAsync(string? posterId, CancellationToken ct)
    {
        var statuses = posterId is null
            ? 0
            : await db.OfficeStatuses.Where(s => s.PostedByUserId == posterId).ExecuteDeleteAsync(ct);
        var reports = await db.QueueReports.Where(r => DeviceHashes.Contains(r.DeviceHash)).ExecuteDeleteAsync(ct);
        var confirmations = await db.Confirmations.Where(c => DeviceHashes.Contains(c.DeviceHash)).ExecuteDeleteAsync(ct);
        return new DemoClearResult(statuses, reports, confirmations);
    }

    // No password and inactive: the account can never sign in; it only owns demo posts.
    private async Task<ApplicationUser> CreatePosterAsync()
    {
        var poster = new ApplicationUser { UserName = PosterEmail, Email = PosterEmail, IsActive = false };
        var created = await users.CreateAsync(poster);
        if (!created.Succeeded)
            throw new InvalidOperationException($"Demo poster not created: {Describe(created)}");
        return poster;
    }

    // The rows are committed; a missed broadcast must not make the request fail.
    private async Task BroadcastAsync(CancellationToken ct)
    {
        try
        {
            await broadcast.BoardChangedAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Demo data broadcast failed");
        }
    }

    private static string Describe(IdentityResult result) =>
        string.Join("; ", result.Errors.Select(e => e.Description));

    private static bool Chance(int percent) => Random.Shared.Next(100) < percent;

    private static T PickOne<T>(IReadOnlyList<T> items) => items[Random.Shared.Next(items.Count)];

    private static T Pick<T>(params (T Value, int Weight)[] options)
    {
        var roll = Random.Shared.Next(options.Sum(o => o.Weight));
        foreach (var (value, weight) in options)
        {
            if (roll < weight) return value;
            roll -= weight;
        }
        throw new InvalidOperationException("Weights must be positive.");
    }
}
