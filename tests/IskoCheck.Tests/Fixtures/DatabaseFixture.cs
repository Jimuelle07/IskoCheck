using IskoCheck.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class DatabaseFixture : IAsyncLifetime
{
    public IskoCheckWebApplicationFactory Factory { get; } = new();

    public async Task InitializeAsync()
    {
        using var scope = Factory.Services.CreateScope();   // boots the app once
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Never drop a non-test database: ConnectionStrings__DefaultConnection also feeds the app,
        // so a developer's real IskoCheck connection must not reach EnsureDeletedAsync.
        var database = new SqlConnectionStringBuilder(db.Database.GetConnectionString()).InitialCatalog;
        if (!database.EndsWith("_Test", StringComparison.OrdinalIgnoreCase))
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