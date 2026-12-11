using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class AdminOfficePinTests(DatabaseFixture db)
{
    private const string TestPassword = "Test-Pass1!";

    [Fact]
    public async Task AdminPinMove_AppearsOnNextLoad()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";

        var page = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains(office.Name, html);
        Assert.Contains("data-lat=\"14.597900\"", html);
        Assert.Contains("data-lng=\"121.008500\"", html);
        var token = AntiforgeryHelper.ExtractToken(html, url);

        var response = await client.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = token,
            ["Latitude"] = "14.598123",
            ["Longitude"] = "121.011456"
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Admin/Offices", response.Headers.Location!.ToString());
        var listing = await client.GetStringAsync(response.Headers.Location);
        Assert.Contains($"{office.Name} has been updated.", listing);
        Assert.Contains($"href=\"{url}\"", listing);

        using var anonymous = db.NewClient();
        var pinsResponse = await anonymous.GetAsync("/Map/Pins");
        Assert.Equal(HttpStatusCode.OK, pinsResponse.StatusCode);
        using var pins = JsonDocument.Parse(await pinsResponse.Content.ReadAsStringAsync());
        var pin = Assert.Single(pins.RootElement.EnumerateArray(), p => p.GetProperty("officeId").GetInt32() == office.Id);
        Assert.Equal(14.598123m, pin.GetProperty("lat").GetDecimal());
        Assert.Equal(121.011456m, pin.GetProperty("lng").GetDecimal());
    }

    [Theory]
    [InlineData("91", "121", "Latitude must be between -90 and 90.")]
    [InlineData("-91", "121", "Latitude must be between -90 and 90.")]
    [InlineData("14.5", "181", "Longitude must be between -180 and 180.")]
    [InlineData("14.5", "-181", "Longitude must be between -180 and 180.")]
    [InlineData("14.5", "121", "Pick a location inside the PUP Main Campus.")]
    public async Task Invalid_coordinates_leave_the_saved_pin_unchanged(string latitude, string longitude, string message)
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";

        var response = await PostFormAsync(client, url, url,
            new() { ["Latitude"] = latitude, ["Longitude"] = longitude });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(message, html);
        Assert.Contains($"value=\"{latitude}\"", html);
        Assert.Contains($"value=\"{longitude}\"", html);
        Assert.Contains(office.Name, html);
        await AssertUnchangedAsync(office);
    }

    [Theory]
    [InlineData("Latitude")]
    [InlineData("Longitude")]
    public async Task Missing_coordinate_is_rejected(string missingField)
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var url = $"/Admin/Offices/{office.Id}/Pin";
        var fields = new Dictionary<string, string> { ["Latitude"] = "0", ["Longitude"] = "0" };
        fields.Remove(missingField);

        var response = await PostFormAsync(client, url, url, fields);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertUnchangedAsync(office);
    }

    [Fact]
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

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var saved = await FindOfficeAsync(office.Id);
        Assert.Equal(14.5981m, saved.Latitude);
        Assert.Equal(121.0112m, saved.Longitude);
        await AssertUnchangedAsync(other);
    }

    [Fact]
    public async Task Anonymous_get_redirects_to_login()
    {
        using var client = db.NewClient();
        var office = await CreateOfficeAsync();
        var response = await client.GetAsync($"/Admin/Offices/{office.Id}/Pin");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Rep_get_is_denied()
    {
        using var client = await SignedInClientAsync(Roles.OfficeRep);
        var office = await CreateOfficeAsync();
        var response = await client.GetAsync($"/Admin/Offices/{office.Id}/Pin");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var denied = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Unknown_id_returns_404_for_get_and_post()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var unknownUrl = "/Admin/Offices/2147483647/Pin";
        var get = await client.GetAsync(unknownUrl);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);

        var post = await PostFormAsync(client, $"/Admin/Offices/{office.Id}/Pin", unknownUrl,
            new() { ["Latitude"] = "14.5", ["Longitude"] = "121" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task Post_without_antiforgery_token_returns_400()
    {
        using var client = await SignedInClientAsync(Roles.Admin);
        var office = await CreateOfficeAsync();
        var response = await client.PostAsync($"/Admin/Offices/{office.Id}/Pin", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Latitude"] = "14.598123", ["Longitude"] = "121.011456"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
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
            Assert.True((await users.CreateAsync(user, TestPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }

        var client = db.NewClient();
        var login = await PostFormAsync(client, "/Account/Login", "/Account/Login",
            new() { ["Email"] = email, ["Password"] = TestPassword });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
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
        Assert.Equal(original.Latitude, saved.Latitude);
        Assert.Equal(original.Longitude, saved.Longitude);
    }
}
