using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class CampusBoundsTests(DatabaseFixture db)
{
    [Fact]
    public async Task Create_rejects_out_of_campus_coordinates_without_creating_an_office()
    {
        using var admin = await SignInAdminAsync();
        const string url = "/Admin/Offices/Create";
        var html = await admin.GetStringAsync(url);
        var name = $"Outside campus {Guid.NewGuid():N}";
        var response = await admin.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, url),
            ["Name"] = name,
            ["Kind"] = ((int)OfficeKind.Other).ToString(),
            ["Building"] = "Main Building",
            ["Latitude"] = "67",
            ["Longitude"] = "69",
            ["SortOrder"] = "0"
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Pick a location inside the PUP Main Campus.", await response.Content.ReadAsStringAsync());
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await ctx.Offices.AnyAsync(o => o.Name == name));
    }

    [Fact]
    public async Task Pins_omits_legacy_outside_offices_and_includes_campus_offices()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var inside = NewOffice(CampusBounds.CenterLat, CampusBounds.CenterLng);
        var outside = NewOffice(67m, 69m);
        ctx.Offices.AddRange(inside, outside);
        await ctx.SaveChangesAsync();

        try
        {
            using var client = db.NewClient();
            var response = await client.GetAsync("/Map/Pins");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var pins = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var offices = pins.RootElement.EnumerateArray().Select(p => p.GetProperty("officeId").GetInt32()).ToArray();
            Assert.Contains(inside.Id, offices);
            Assert.DoesNotContain(outside.Id, offices);
        }
        finally
        {
            await ctx.Offices.Where(o => o.Id == inside.Id || o.Id == outside.Id).ExecuteDeleteAsync();
        }
    }

    private static Office NewOffice(decimal latitude, decimal longitude) => new()
    {
        Name = $"Campus bounds office {Guid.NewGuid():N}",
        Kind = OfficeKind.Other,
        Building = "Main Building",
        Latitude = latitude,
        Longitude = longitude,
        IsActive = true
    };

    private async Task<HttpClient> SignInAdminAsync()
    {
        var email = $"campus-bounds-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.CreateAsync(user, "Test-Pass1!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Roles.Admin)).Succeeded);
        }

        var client = db.NewClient();
        var html = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login"),
            ["Email"] = email,
            ["Password"] = "Test-Pass1!"
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }
}
