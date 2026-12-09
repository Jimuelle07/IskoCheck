﻿using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

public class DatabaseFixture : IAsyncLifetime
{
    public IskoCheckWebApplicationFactory Factory { get; } = new();

    public FakeTimeProvider Clock => (FakeTimeProvider)Factory.Services.GetRequiredService<TimeProvider>();

    public HttpClient NewClient() =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public void Advance(TimeSpan by) => Clock.Advance(by);

    // Tests seed the database directly, so the board cache must be evicted before reading it.
    public Task ResetBoardCacheAsync() =>
        Factory.Services.GetRequiredService<BroadcastCoalescer>().InvalidateBoardAsync();

    // Jumps to the given Manila wall-clock time on the next service day. Rows other tests
    // wrote "now" (e.g. an hour-long suspension) are then in the past.
    public void AdvanceToNextServiceDay(TimeOnly manilaTime)
    {
        var clock = Factory.Services.GetRequiredService<ClockService>();
        var target = clock.ToUtc(clock.Today().AddDays(1).ToDateTime(manilaTime));
        Advance(target - Clock.GetUtcNow().UtcDateTime);
    }

    public async Task InitializeAsync()
    {
        using var scope = Factory.Services.CreateScope();   // boots the app once
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Never drop a non-test database: ConnectionStrings__DefaultConnection also feeds the app,
        // so a developer's real IskoCheck connection must not reach EnsureDeletedAsync.
        var database = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Database;
        if (database is null || !database.EndsWith("_Test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Refusing to drop database '{database}': integration tests only run against a database whose name ends with '_Test'. " +
                "Point ConnectionStrings__DefaultConnection at a test database such as IskoCheck_Test.");
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var r in new[] { "Admin", "OfficeRep" })
            if (!await roles.RoleExistsAsync(r))
                await roles.CreateAsync(new IdentityRole(r));
    }

    public async Task DisposeAsync() => await Factory.DisposeAsync();
}