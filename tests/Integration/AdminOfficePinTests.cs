using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class AdminOfficePinTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestPassword = "Test-Pass1!";

    [Test]
    public async Task AdminPinMove_AppearsOnNextLoad()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";

        var page = await client.GetAsync(url);
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await page.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain(office.Name));
        Assert.That(html, Does.Contain("data-lat=\"14.597900\""));
        Assert.That(html, Does.Contain("data-lng=\"121.008500\""));
        var token = AntiforgeryHelper.ExtractToken(html, url);

        var response = await client.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = token,
            ["Latitude"] = "14.598123",
            ["Longitude"] = "121.011456"
        }));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Is.EqualTo("/Admin/Offices"));
        var listing = await client.GetStringAsync(response.Headers.Location);
        Assert.That(listing, Does.Contain($"{office.Name} has been updated."));
        Assert.That(listing, Does.Contain($"href=\"{url}\""));

        using var anonymous = db.NewClient();
        var pinsResponse = await anonymous.GetAsync("/Map/Pins");
        Assert.That(pinsResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var pins = JsonDocument.Parse(await pinsResponse.Content.ReadAsStringAsync());
        var officePins = pins.RootElement.EnumerateArray().Where(p => p.GetProperty("officeId").GetInt32() == office.Id).ToList();
        Assert.That(officePins, Has.Exactly(1).Items);
        var pin = officePins[0];
        Assert.That(pin.GetProperty("lat").GetDecimal(), Is.EqualTo(14.598123m));
        Assert.That(pin.GetProperty("lng").GetDecimal(), Is.EqualTo(121.011456m));
    }

    [TestCase("91", "121", "Latitude must be between -90 and 90.")]
    [TestCase("-91", "121", "Latitude must be between -90 and 90.")]
    [TestCase("14.5", "181", "Longitude must be between -180 and 180.")]
    [TestCase("14.5", "-181", "Longitude must be between -180 and 180.")]
    [TestCase("14.5", "121", "Pick a location inside the PUP Main Campus.")]
    public async Task Invalid_coordinates_leave_the_saved_pin_unchanged(string latitude, string longitude, string message)
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";

        var response = await PostFormAsync(client, url, url,
            new() { ["Latitude"] = latitude, ["Longitude"] = longitude });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain(message));
        Assert.That(html, Does.Contain($"value=\"{latitude}\""));
        Assert.That(html, Does.Contain($"value=\"{longitude}\""));
        Assert.That(html, Does.Contain(office.Name));
        await AssertUnchangedAsync(office);
    }

    [TestCase("Latitude")]
    [TestCase("Longitude")]
    public async Task Missing_coordinate_is_rejected(string missingField)
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";
        var fields = new Dictionary<string, string> { ["Latitude"] = "0", ["Longitude"] = "0" };
        fields.Remove(missingField);

        var response = await PostFormAsync(client, url, url, fields);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await AssertUnchangedAsync(office);
    }

    [Test]
    public async Task Route_id_wins_over_posted_ids()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var other = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";

        var response = await PostFormAsync(client, url, url, new()
        {
            ["id"] = other.Id.ToString(), ["OfficeId"] = other.Id.ToString(),
            ["Latitude"] = "14.5981", ["Longitude"] = "121.0112"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var saved = await FindOfficeAsync(office.Id);
        Assert.That(saved.Latitude, Is.EqualTo(14.5981m));
        Assert.That(saved.Longitude, Is.EqualTo(121.0112m));
        await AssertUnchangedAsync(other);
    }

    [Test]
    public async Task Anonymous_get_redirects_to_login()
    {
        using var client = db.NewClient();
        var office = await CreateOfficeAsync();
        var response = await client.GetAsync($"/Admin/Offices/{office.Id}/Pin");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
    }

    [Test]
    public async Task Rep_get_is_denied()
    {
        using var client = await SignedInClientAsync(Roles.OfficeRep);
        var office = await CreateOfficeAsync();
        var response = await client.GetAsync($"/Admin/Offices/{office.Id}/Pin");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var denied = await client.GetAsync(response.Headers.Location);
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Unknown_id_returns_404_for_get_and_post()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var unknownUrl = "/Admin/Offices/2147483647/Pin";
        var get = await client.GetAsync(unknownUrl);
        Assert.That(get.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var post = await PostFormAsync(client, $"/Admin/Offices/{office.Id}/Pin", unknownUrl,
            new() { ["Latitude"] = "14.5", ["Longitude"] = "121" });
        Assert.That(post.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Post_without_antiforgery_token_returns_400()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var response = await client.PostAsync($"/Admin/Offices/{office.Id}/Pin", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Latitude"] = "14.598123", ["Longitude"] = "121.011456"
        }));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await AssertUnchangedAsync(office);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string formPage, string postUrl, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(formPage);
        fields[AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, formPage);
        return await client.PostAsync(postUrl, new FormUrlEncodedContent(fields));
    }

    private async Task<HttpClient> SignedInClientAsync(string role)
    {
        var email = $"pin-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(user, TestPassword)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, role)).Succeeded, Is.True);
        }

        var client = db.NewClient();
        var login = await PostFormAsync(client, "/Account/Login", "/Account/Login",
            new() { ["Email"] = email, ["Password"] = TestPassword });
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return client;
    }

    private async Task<Office> CreateOfficeAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office
        {
            Name = $"Pin office {Guid.NewGuid():N}", Kind = OfficeKind.Other, Building = "Annex",
            Latitude = 14.5979m, Longitude = 121.0085m, IsActive = true
        };
        ctx.Offices.Add(office);
        await ctx.SaveChangesAsync();
        return office;
    }

    private async Task<Office> FindOfficeAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Offices.AsNoTracking().SingleAsync(o => o.Id == id);
    }

    private async Task AssertUnchangedAsync(Office original)
    {
        var saved = await FindOfficeAsync(original.Id);
        Assert.That(saved.Latitude, Is.EqualTo(original.Latitude));
        Assert.That(saved.Longitude, Is.EqualTo(original.Longitude));
    }
}
