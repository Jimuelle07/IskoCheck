using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[Collection("Integration")]
public class PrivacyNoticeTests(DatabaseFixture db)
{
    [Fact]
    public async Task Privacy_ReturnsNoticeWithDataPrivacyActAndPrivacyCommitment()
    {
        var response = await db.NewClient().GetAsync("/Privacy");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Data Privacy Act of 2012", html);
        Assert.Contains("never", html);
    }

    [Fact]
    public async Task WindowDetails_ShowsPrivacyNoticeBeforeGoogleSignIn()
    {
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync($"/Window/{windowId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var signInIndex = html.IndexOf("Sign in with Google", StringComparison.Ordinal);
        Assert.True(signInIndex >= 0);
        var privacyLinkIndex = html.LastIndexOf("href=\"/Privacy\"", signInIndex, StringComparison.Ordinal);
        Assert.True(privacyLinkIndex >= 0);
        var noticeIndex = html.IndexOf("Privacy Notice", privacyLinkIndex, StringComparison.Ordinal);
        Assert.True(noticeIndex >= privacyLinkIndex && noticeIndex < signInIndex);
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        db.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Google:ClientId"] = "test-client-id",
                ["Google:ClientSecret"] = "test-client-secret"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(db.Clock);
                services.PostConfigure<GoogleOptions>("Google", options =>
                {
                    options.ClientId = "test-client-id";
                    options.ClientSecret = "test-client-secret";
                    options.Backchannel = new HttpClient(new GoogleBackchannelHandler());
                });
            });
        });

    private async Task<int> CreateWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var window = new ServiceWindow
        {
            Office = new Office
            {
                Name = $"Privacy notice office {suffix}",
                Kind = OfficeKind.Registrar,
                Building = "Main",
                Latitude = 14.5979m,
                Longitude = 121.0085m,
                IsActive = true
            },
            Name = $"Privacy notice window {suffix}",
            RoleLabel = "Registrar window rep",
            IsActive = true
        };
        context.ServiceWindows.Add(window);
        await context.SaveChangesAsync();
        return window.Id;
    }

    private sealed class GoogleBackchannelHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal)
                ? "{\"access_token\":\"test-access-token\",\"token_type\":\"Bearer\",\"expires_in\":3600}"
                : "{\"sub\":\"test-sub-1\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response)
            });
        }
    }
}
