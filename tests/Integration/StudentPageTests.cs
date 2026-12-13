using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[Collection("Integration")]
public class StudentPageTests(DatabaseFixture db)
{
    [Fact]
    public async Task StudentPage_ShowsGoogleOptionsAndPreservesLocalReturnUrl()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Student?returnUrl=%2FWindow%2F123%23report");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Sign in with Google", html);
        Assert.Contains("Create an account with Google", html);
        Assert.Contains("href=\"/Privacy\"", html);
        var signInHrefs = Regex.Matches(html, "href=\"([^\"]*Student/SignIn[^\"]*)\"")
            .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))
            .ToArray();
        Assert.Equal(2, signInHrefs.Length);
        Assert.All(signInHrefs, href => Assert.Contains("returnUrl=%2FWindow%2F123%23report", href));
    }

    [Fact]
    public async Task StudentPage_ReplacesExternalReturnUrlWithRoot()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Student?returnUrl=https%3A%2F%2Fevil.example");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var signInHrefs = Regex.Matches(html, "href=\"([^\"]*Student/SignIn[^\"]*)\"")
            .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))
            .ToArray();
        Assert.Equal(2, signInHrefs.Length);
        Assert.All(signInHrefs, href => Assert.Contains("returnUrl=%2F", href));
        Assert.DoesNotContain("evil.example", string.Join(" ", signInHrefs));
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
