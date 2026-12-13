using IskoCheck.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace IskoCheck.Web.Services;

public class DataRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<DataRetentionService> logger) : BackgroundService
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), timeProvider, stoppingToken);
            await SafePurgeAsync(stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromHours(24), timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await SafePurgeAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    public async Task<int> PurgeOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = timeProvider.GetUtcNow().UtcDateTime - Retention;

        var queueReports = await db.QueueReports
            .Where(x => x.CreatedAtUtc < cutoff)
            .ExecuteDeleteAsync(ct);
        var confirmations = await db.Confirmations
            .Where(x => x.CreatedAtUtc < cutoff)
            .ExecuteDeleteAsync(ct);
        var usageEvents = await db.UsageEvents
            .Where(x => x.CreatedAtUtc < cutoff)
            .ExecuteDeleteAsync(ct);

        logger.LogInformation(
            "Purged expired data: {QueueReports} queue reports, {Confirmations} confirmations, {UsageEvents} usage events",
            queueReports, confirmations, usageEvents);
        return queueReports + confirmations + usageEvents;
    }

    private async Task SafePurgeAsync(CancellationToken ct)
    {
        try
        {
            await PurgeOnceAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Data retention purge failed");
        }
    }
}
