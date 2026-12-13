using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[Collection("Integration")]
public class DataRetentionTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task PurgeOnce_RemovesRowsOlderThanRetentionAndKeepsRecentRows()
    {
        int windowId;
        var now = fixture.Clock.GetUtcNow().UtcDateTime;
        var oldDate = now.AddDays(-91);
        var recentDate = now.AddDays(-89);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var suffix = Guid.NewGuid().ToString("N");
            var office = new Office
            {
                Name = $"Retention office {suffix}",
                Kind = OfficeKind.Registrar,
                Building = "Main",
                Latitude = 14.5979m,
                Longitude = 121.0085m,
                IsActive = true
            };
            var window = new ServiceWindow
            {
                Office = office,
                Name = $"Retention window {suffix}",
                RoleLabel = "Registrar window rep",
                IsActive = true
            };
            db.ServiceWindows.Add(window);
            await db.SaveChangesAsync();
            windowId = window.Id;

            db.QueueReports.AddRange(
                QueueReport(oldDate, windowId, $"{suffix[..32]}00000000000000000000000000000000"),
                QueueReport(recentDate, windowId, $"{suffix[..32]}00000000000000000000000000000001"));
            db.Confirmations.AddRange(
                Confirmation(oldDate, windowId, $"{suffix[..32]}00000000000000000000000000000002"),
                Confirmation(recentDate, windowId, $"{suffix[..32]}00000000000000000000000000000003"));
            db.UsageEvents.AddRange(
                UsageEvent(oldDate, windowId, $"{suffix[..32]}00000000000000000000000000000004"),
                UsageEvent(recentDate, windowId, $"{suffix[..32]}00000000000000000000000000000005"));
            await db.SaveChangesAsync();
        }

        int purged;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetServices<IHostedService>()
                .OfType<DataRetentionService>().Single();
            purged = await service.PurgeOnceAsync(CancellationToken.None);
        }

        Assert.Equal(3, purged);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.QueueReports.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc < now.AddDays(-90)));
            Assert.Equal(1, await db.QueueReports.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc == recentDate));
            Assert.Equal(0, await db.Confirmations.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc < now.AddDays(-90)));
            Assert.Equal(1, await db.Confirmations.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc == recentDate));
            Assert.Equal(0, await db.UsageEvents.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc < now.AddDays(-90)));
            Assert.Equal(1, await db.UsageEvents.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc == recentDate));
        }
    }

    private static QueueReport QueueReport(DateTime createdAtUtc, int windowId, string hash) => new()
    {
        ServiceWindowId = windowId,
        Level = QueueLevel.Short,
        CreatedAtUtc = createdAtUtc,
        ServiceDate = DateOnly.FromDateTime(createdAtUtc),
        DeviceHash = hash,
        StudentHash = hash
    };

    private static Confirmation Confirmation(DateTime createdAtUtc, int windowId, string hash) => new()
    {
        ServiceWindowId = windowId,
        ServiceDate = DateOnly.FromDateTime(createdAtUtc),
        Matched = true,
        CreatedAtUtc = createdAtUtc,
        DeviceHash = hash
    };

    private static UsageEvent UsageEvent(DateTime createdAtUtc, int windowId, string hash) => new()
    {
        Type = UsageEventType.DecisionReported,
        ServiceWindowId = windowId,
        Value = "Went",
        DeviceHash = hash,
        ServiceDate = DateOnly.FromDateTime(createdAtUtc),
        CreatedAtUtc = createdAtUtc
    };
}
