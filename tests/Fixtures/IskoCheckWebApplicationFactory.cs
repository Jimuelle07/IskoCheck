using System.Net;
using IskoCheck.Web.Services;
using IskoCheck.Web.Services.Suspensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

public class IskoCheckWebApplicationFactory : WebApplicationFactory<Program>
{
    // Default is local PostgreSQL; CI points ConnectionStrings__DefaultConnection at its postgres:17 service.
    public static readonly string TestConnection =
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? "Host=localhost;Port=5432;Database=IskoCheck_Test;Username=postgres;Password=postgres";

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
    
            // Keep tests off the network: tests call these services' one-shot methods themselves.
            var hosted = services.Where(d =>
                d.ServiceType == typeof(IHostedService) &&
                (d.ImplementationType == typeof(SuspensionPollingService) ||
                 d.ImplementationType == typeof(DataRetentionService))).ToList();
            foreach (var d in hosted) services.Remove(d);

            services.AddSingleton<DataRetentionService>();

            // fake clock
            services.RemoveAll<TimeProvider>();
            // 00:00 UTC = 08:00 Manila, like the old default, but in the future: the default
            // year 2000 made ic_did's 365-day expiry already past, so the test client dropped it.
            services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero)));

            services.AddHttpClient("turnstile")
                .ConfigurePrimaryHttpMessageHandler(() => new TurnstileHandler());
        });
    }

    private sealed class TurnstileHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true}""", System.Text.Encoding.UTF8, "application/json")
            });
    }
}