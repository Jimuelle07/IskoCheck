using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public class StudentPageTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task StudentPage_ShowsGoogleOptionsAndPreservesLocalReturnUrl()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Student?returnUrl=%2FWindow%2F123%23report");
        var html = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(html, Does.Contain("Sign in with Google"));
        Assert.That(html, Does.Contain("Create an account with Google"));
        Assert.That(html, Does.Contain("href=\"/Privacy\""));
        var signInHrefs = Regex.Matches(html, "href=\"([^\"]*Student/SignIn[^\"]*)\"")
            .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))
            .ToArray();
        Assert.That(signInHrefs.Length, Is.EqualTo(2));
        foreach (var href in signInHrefs)
            Assert.That(href, Does.Contain("returnUrl=%2FWindow%2F123%23report"));
    }

    [Test]
    public async Task StudentPage_ReplacesExternalReturnUrlWithRoot()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Student?returnUrl=https%3A%2F%2Fevil.example");
        var html = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var signInHrefs = Regex.Matches(html, "href=\"([^\"]*Student/SignIn[^\"]*)\"")
            .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))
            .ToArray();
        Assert.That(signInHrefs.Length, Is.EqualTo(2));
        foreach (var href in signInHrefs)
            Assert.That(href, Does.Contain("returnUrl=%2F"));
        Assert.That(string.Join(" ", signInHrefs), Does.Not.Contain("evil.example"));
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
                });
            });
        });
}
