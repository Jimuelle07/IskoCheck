using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

public class RepAreaTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Anonymous_visitor_is_redirected_to_login_with_a_local_return_url()
    {
        var client = db.Factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Rep");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.Contain("/Account/Login?ReturnUrl=%2FRep"));
    }

    [Test]
    public async Task Default_routes_still_resolve()
    {
        var client = db.Factory.CreateClient();

        var home = await client.GetAsync("/");
        var login = await client.GetAsync("/Account/Login");

        home.EnsureSuccessStatusCode();
        login.EnsureSuccessStatusCode();
    }
}