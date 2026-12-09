namespace IskoCheck.Web.Services.Suspensions;

using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

/// <summary>
/// Keeps the suspension layer current (F-004, D5): one pass at startup, then one pass every
/// <see cref="SuspensionsOptions.PollMinutes"/>. Only configured URLs are fetched; a failing source
/// is logged and skipped, and duplicates are suppressed by the unique <c>ExternalId</c> index.
/// </summary>
public class SuspensionPollingService(
    IOptions<SuspensionsOptions> options,
    SuspensionSourceFetcher fetcher,
    SuspensionClassifier classifier,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    BroadcastCoalescer broadcast,
    ILogger<SuspensionPollingService> logger) : BackgroundService
{
    private readonly object _seenGate = new();
    private readonly HashSet<string> _seenExternalIds = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _seenLoadGate = new(1, 1);
    private bool _seenLoaded;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await SafePollAsync(stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.PollMinutes), timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await SafePollAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    // An unexpected failure (e.g. database down) must not kill the loop: BackgroundService would stop the host.
    private async Task SafePollAsync(CancellationToken ct)
    {
        try
        {
            await PollOnceAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Suspension poll failed.");
        }
    }

    /// <summary>One pass over every enabled source. Returns the number of rows inserted.</summary>
    public async Task<int> PollOnceAsync(CancellationToken ct)
    {
        var inserted = 0;

        foreach (var source in fetcher.EnabledSources)
        {
            try
            {
                inserted += await PollSourceAsync(source, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var reason = ex is SuspensionSourceException { StatusCode: { } status } ? status.ToString() : ex.Message;
                logger.LogWarning(ex, "Suspension source {Source} failed: {Reason}", source.Name, reason);
            }
        }

        if (inserted > 0)
            await broadcast.SuspensionChangedAsync(ct);

        return inserted;
    }

    private async Task<int> PollSourceAsync(SuspensionSourceEntry source, CancellationToken ct)
    {
        var items = await fetcher.FetchAsync(source, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var inserted = 0;

        await _seenLoadGate.WaitAsync(ct);
        try
        {
            if (!_seenLoaded)
            {
                var externalIds = await db.Suspensions.Select(s => s.ExternalId).ToListAsync(ct);
                lock (_seenGate)
                    _seenExternalIds.UnionWith(externalIds);
                _seenLoaded = true;
            }
        }
        finally
        {
            _seenLoadGate.Release();
        }

        foreach (var item in items)
        {
            var result = classifier.Classify(item.Title, item.Link, item.PublishedAtUtc, source.SourceKind);
            if (!result.IsSuspension)
                continue;
            lock (_seenGate)
            {
                if (_seenExternalIds.Contains(result.ExternalId))
                    continue;
            }

            var row = new Suspension
            {
                SourceKind = source.SourceKind,
                SourceUrl = Truncate(item.Link, 500),
                Title = Truncate(item.Title, 300),
                Type = result.Type,
                StartsAtUtc = result.StartsAtUtc,
                EndsAtUtc = result.EndsAtUtc,
                PublishedAtUtc = item.PublishedAtUtc,
                IngestedAtUtc = now,
                Origin = SuspensionOrigin.AutoIngested,
                ExternalId = result.ExternalId
            };
            db.Suspensions.Add(row);

            // One save per row so an overlapping poll that wins the unique index only skips that row.
            try
            {
                await db.SaveChangesAsync(ct);
                lock (_seenGate)
                    _seenExternalIds.Add(row.ExternalId);
                inserted++;
            }
            catch (DbUpdateException ex)
            {
                db.Entry(row).State = EntityState.Detached;
                if (!DbErrors.IsUniqueViolation(ex))
                    throw; // not a duplicate: let the source's error boundary log it
                lock (_seenGate)
                    _seenExternalIds.Add(row.ExternalId);
            }
        }

        return inserted;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
