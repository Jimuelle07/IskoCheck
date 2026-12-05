using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

[Collection("Integration")]
public class RepAreaTests(DatabaseFixture db)
{
    [Fact]
    public async Task Anonymous_visitor_is_redirected_to_login_with_a_local_return_url()
    {
        var client = db.Factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Rep");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(
            "/Account/Login?ReturnUrl=%2FRep",
            response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Default_routes_still_resolve()
    {
        var client = db.Factory.CreateClient();

        var home = await client.GetAsync("/");
        var login = await client.GetAsync("/Account/Login");

        home.EnsureSuccessStatusCode();
        login.EnsureSuccessStatusCode();
    }
}