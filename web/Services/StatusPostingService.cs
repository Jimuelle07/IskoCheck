using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;

namespace IskoCheck.Web.Services;

public readonly record struct StatusPost(WindowState State, string? Note, bool CutoffReached);

public sealed class StatusPostingService(
    AppDbContext db,
    TimeProvider time,
    ClockService clock,
    BroadcastCoalescer broadcast,
    ILogger<StatusPostingService> logger)
{
    public async Task<int> PostAsync(
        IReadOnlyCollection<ServiceWindow> windows,
        StatusPost post,
        ApplicationUser by,
        string roleLabel,
        CancellationToken ct = default)
    {
        if (windows.Count == 0) return 0;

        var note = post.Note?.Trim();
        var now = time.GetUtcNow().UtcDateTime;
        var today = clock.Today();
        foreach (var window in windows)
        {
            db.OfficeStatuses.Add(new OfficeStatus
            {
                ServiceWindowId = window.Id,
                State = post.State,
                Note = string.IsNullOrEmpty(note) ? null : note,
                CutoffReached = post.CutoffReached,
                PostedAtUtc = now,
                ServiceDate = today,
                PostedByUserId = by.Id,
                RoleLabelSnapshot = roleLabel
            });
        }
        await db.SaveChangesAsync(ct);

        // The rows are committed; a missed broadcast must not make a saved post fail.
        try
        {
            if (windows.Count == 1)
                await broadcast.WindowUpdatedAsync(windows.First().Id, ct);
            else
                await broadcast.BoardChangedAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Status broadcast failed after posting to {WindowCount} windows", windows.Count);
        }

        return windows.Count;
    }
}
