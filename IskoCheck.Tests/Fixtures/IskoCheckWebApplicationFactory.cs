using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

public class IskoCheckWebApplicationFactory : WebApplicationFactory<Program>
{
    // SQL Server 2025 Express (SQLEXPRESS) by default; ConnectionStrings__DefaultConnection
    // overrides it on any machine (CI points it at the 2025 container).
    public static readonly string TestConnection =
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? "Server=localhost\\SQLEXPRESS;Database=IskoCheck_Test;Trusted_Connection=True;MultipleActiveResultSets=true;Encrypt=True;TrustServerCertificate=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // UseSetting is more reliable than ConfigureAppConfiguration
        // when Program.cs reads config eagerly (minimal hosting)
        builder.UseSetting("ConnectionStrings:DefaultConnection", TestConnection); // use your real key
        builder.UseSetting("Seed:AdminEmail", "");     // your real seed keys
        builder.UseSetting("Seed:AdminPassword", "");
        builder.UseSetting("Device:Salt", "test-salt"); // your real salt key

        builder.ConfigureServices(services =>
        {
    
            // TODO: restore once SuspensionPollingService exists (keeps tests off the network)
            // // remove the suspension polling hosted service
            // var hosted = services.Where(d =>
            //     d.ServiceType == typeof(IHostedService) &&
            //     d.ImplementationType == typeof(SuspensionPollingService)).ToList();
            // foreach (var d in hosted) services.Remove(d);

            // fake clock
            services.RemoveAll<TimeProvider>();
            // 00:00 UTC = 08:00 Manila, like the old default, but in the future: the default
            // year 2000 made ic_did's 365-day expiry already past, so the test client dropped it.
            services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        });
    }
}