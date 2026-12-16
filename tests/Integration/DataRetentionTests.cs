using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class DataRetentionTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task PurgeOnce_RemovesRowsOlderThanRetentionAndKeepsRecentRows()
    {
        int windowId;
        var now = db.Clock.GetUtcNow().UtcDateTime;
        var oldDate = now.AddDays(-91);
        var recentDate = now.AddDays(-89);

        using (var scope = db.Factory.Services.CreateScope())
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
        using (var scope = db.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<DataRetentionService>();
            purged = await service.PurgeOnceAsync(CancellationToken.None);
        }

        Assert.That(purged, Is.EqualTo(3));
        using (var scope = db.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.That(await db.QueueReports.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc < now.AddDays(-90)), Is.EqualTo(0));
            Assert.That(await db.QueueReports.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc == recentDate), Is.EqualTo(1));
            Assert.That(await db.Confirmations.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc < now.AddDays(-90)), Is.EqualTo(0));
            Assert.That(await db.Confirmations.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc == recentDate), Is.EqualTo(1));
            Assert.That(await db.UsageEvents.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc < now.AddDays(-90)), Is.EqualTo(0));
            Assert.That(await db.UsageEvents.CountAsync(x => x.ServiceWindowId == windowId && x.CreatedAtUtc == recentDate), Is.EqualTo(1));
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
