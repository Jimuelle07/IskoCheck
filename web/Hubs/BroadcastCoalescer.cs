using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.SignalR;

namespace IskoCheck.Web.Hubs;

/// <summary>
/// Single gateway for board-changing writes (D3, deployment §3.2). Every write evicts the cached
/// board right away, so no GET after the write can serve stale cards. Structural changes send
/// <c>boardChanged</c> immediately. Window notifications are coalesced: at most one
/// <c>windowUpdated</c> per window every <see cref="Interval"/>, with a trailing send for later writes.
/// </summary>
public sealed class BroadcastCoalescer(
    IHubContext<StatusHub> hub,
    IOutputCacheStore cache,
    TimeProvider time,
    ILogger<BroadcastCoalescer> logger)
{
    public const string BoardPolicy = "board";
    public const string BoardTag = "board";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly Dictionary<int, DateTimeOffset> _lastSent = new();
    private readonly HashSet<int> _scheduled = new();

    public async Task BoardChangedAsync(CancellationToken ct = default)
    {
        await cache.EvictByTagAsync(BoardTag, ct);
        try
        {
            await hub.Clients.All.SendAsync(StatusHub.BoardChanged, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "boardChanged broadcast failed");
        }
    }

    public async Task WindowUpdatedAsync(int windowId, CancellationToken ct = default)
    {
        await cache.EvictByTagAsync(BoardTag, ct);

        var now = time.GetUtcNow();
        bool sendNow;
        TimeSpan wait = TimeSpan.Zero;
        lock (_gate)
        {
            // A trailing send is already queued for this window; it will carry the latest state.
            if (_scheduled.Contains(windowId))
                return;

            var due = _lastSent.TryGetValue(windowId, out var last) ? last + Interval : now;
            sendNow = due <= now;
            if (sendNow)
                _lastSent[windowId] = now;
            else
            {
                _scheduled.Add(windowId);
                wait = due - now;
            }
        }

        if (sendNow)
            await hub.Clients.All.SendAsync(StatusHub.WindowUpdated, windowId, ct);
        else
            _ = SendTrailingAsync(windowId, wait);
    }

    public async Task SuspensionChangedAsync(CancellationToken ct = default)
    {
        await cache.EvictByTagAsync(BoardTag, ct);
        await hub.Clients.All.SendAsync(StatusHub.SuspensionChanged, ct);
    }

    private async Task SendTrailingAsync(int windowId, TimeSpan wait)
    {
        try
        {
            await Task.Delay(wait);
            lock (_gate)
            {
                _scheduled.Remove(windowId);
                _lastSent[windowId] = time.GetUtcNow();
            }
            await hub.Clients.All.SendAsync(StatusHub.WindowUpdated, windowId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Trailing windowUpdated broadcast failed for window {WindowId}", windowId);
        }
    }
}
