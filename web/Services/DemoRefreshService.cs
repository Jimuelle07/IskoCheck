using Microsoft.Extensions.Options;

namespace IskoCheck.Web.Services;

/// <summary>
/// While Demo:Enabled is on and an admin has started a demo, re-randomizes the demo data at startup
/// (Render's free instance restarts after sleeping) and every <see cref="DemoOptions.RefreshMinutes"/>.
/// </summary>
public sealed class DemoRefreshService(
    IOptions<DemoOptions> options,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<DemoRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        try
        {
            await SafeRefreshAsync(stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.RefreshMinutes), timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await SafeRefreshAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    // A failed refresh (e.g. database down) must not kill the loop: BackgroundService would stop the host.
    private async Task SafeRefreshAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<DemoDataService>().RefreshAsync(ct);
            if (result is not null)
                logger.LogInformation("Demo data refreshed: {Windows} windows.", result.Windows);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Demo data refresh failed.");
        }
    }
}
