using System.Globalization;
using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class UnplacedOfficeTests(DatabaseFixture db)
{
    [Fact]
    public async Task Unknown_location_stays_on_board_and_can_be_placed_with_pin_tool()
    {
        using var admin = await SignInAdminAsync();
        using var anonymous = db.NewClient();
        var name = $"Unplaced office {Guid.NewGuid():N}";
        await db.ResetBoardCacheAsync();
        await anonymous.GetStringAsync("/Board/Cards");

        var response = await PostFormAsync(admin, "/Admin/Offices/Create", OfficeForm(name));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var office = await FindOfficeAsync(name);

        try
        {
            Assert.Null(office.Building);
            Assert.Null(office.Latitude);
            Assert.Null(office.Longitude);
            Assert.True(office.IsActive);
            var board = await anonymous.GetStringAsync("/Board/Cards");
            Assert.Contains($"data-office=\"{name}\"", board);
            Assert.Contains("No service windows listed yet.", await anonymous.GetStringAsync($"/Board/Office/{office.Id}"));
            using (var pins = JsonDocument.Parse(await anonymous.GetStringAsync("/Map/Pins")))
                Assert.DoesNotContain(pins.RootElement.EnumerateArray(), p => p.GetProperty("officeId").GetInt32() == office.Id);

            var listing = await admin.GetStringAsync("/Admin/Offices");
            var tbody = listing.IndexOf("<tbody", StringComparison.Ordinal);
            var rowStart = listing.IndexOf(name, tbody, StringComparison.Ordinal);
            Assert.True(rowStart >= 0);
            var rowEnd = listing.IndexOf("</tr>", rowStart, StringComparison.Ordinal);
            var row = listing[listing.LastIndexOf("<tr", rowStart, StringComparison.Ordinal)..rowEnd];
            Assert.Contains("Location not yet confirmed", row);
            Assert.Contains("Not on map", row);
            var pinUrl = $"/Admin/Offices/{office.Id}/Pin";
            Assert.Contains($"href=\"{pinUrl}\"", row);

            var pinPage = await admin.GetAsync(pinUrl);
            Assert.Equal(HttpStatusCode.OK, pinPage.StatusCode);
            var html = await pinPage.Content.ReadAsStringAsync();
            var placed = await admin.PostAsync(pinUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, pinUrl),
                ["Latitude"] = CampusBounds.CenterLat.ToString(CultureInfo.InvariantCulture),
                ["Longitude"] = CampusBounds.CenterLng.ToString(CultureInfo.InvariantCulture)
            }));
            Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
            var saved = await FindOfficeAsync(name);
            Assert.Equal(CampusBounds.CenterLat, saved.Latitude);
            Assert.Equal(CampusBounds.CenterLng, saved.Longitude);
            Assert.Null(saved.Building);

            using var placedPins = JsonDocument.Parse(await anonymous.GetStringAsync("/Map/Pins"));
            var pin = Assert.Single(placedPins.RootElement.EnumerateArray(), p => p.GetProperty("officeId").GetInt32() == office.Id);
            Assert.Equal(CampusBounds.CenterLat, pin.GetProperty("lat").GetDecimal());
            Assert.Equal(CampusBounds.CenterLng, pin.GetProperty("lng").GetDecimal());
        }
        finally
        {
            await DeleteOfficeAsync(office.Id);
        }
    }

    [Theory]
    [InlineData("Latitude")]
    [InlineData("Longitude")]
    public async Task Create_rejects_a_single_coordinate(string coordinate)
    {
        using var admin = await SignInAdminAsync();
        var name = $"Partial location {Guid.NewGuid():N}";
        var fields = OfficeForm(name);
        fields[coordinate] = (coordinate == "Latitude" ? CampusBounds.CenterLat : CampusBounds.CenterLng)
            .ToString(CultureInfo.InvariantCulture);

        var response = await PostFormAsync(admin, "/Admin/Offices/Create", fields);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Enter both latitude and longitude, or leave both empty.", await response.Content.ReadAsStringAsync());
        using var scope = db.Factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Offices.AnyAsync(o => o.Name == name));
    }

    [Theory]
    [InlineData("Latitude")]
    [InlineData("Longitude")]
    public async Task Pin_requires_both_coordinates_even_when_office_is_unplaced(string missingCoordinate)
    {
        using var admin = await SignInAdminAsync();
        var name = $"Unplaced pin validation {Guid.NewGuid():N}";
        var created = await PostFormAsync(admin, "/Admin/Offices/Create", OfficeForm(name));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var office = await FindOfficeAsync(name);

        try
        {
            var fields = new Dictionary<string, string>
            {
                ["Latitude"] = CampusBounds.CenterLat.ToString(CultureInfo.InvariantCulture),
                ["Longitude"] = CampusBounds.CenterLng.ToString(CultureInfo.InvariantCulture)
            };
            fields.Remove(missingCoordinate);
            var response = await PostFormAsync(admin, $"/Admin/Offices/{office.Id}/Pin", fields);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var saved = await FindOfficeAsync(name);
            Assert.Null(saved.Latitude);
            Assert.Null(saved.Longitude);
        }
        finally
        {
            await DeleteOfficeAsync(office.Id);
        }
    }

    private static Dictionary<string, string> OfficeForm(string name) => new()
    {
        ["Name"] = name,
        ["Kind"] = ((int)OfficeKind.Other).ToString(),
        ["Building"] = "   ",
        ["Latitude"] = "",
        ["Longitude"] = "",
        ["SortOrder"] = "0"
    };

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string url, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(url);
        fields[AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, url);
        return await client.PostAsync(url, new FormUrlEncodedContent(fields));
    }

    private async Task<Office> FindOfficeAsync(string name)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Offices.AsNoTracking().SingleAsync(o => o.Name == name);
    }

    private async Task DeleteOfficeAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Offices.Where(o => o.Id == id).ExecuteDeleteAsync();
        await db.ResetBoardCacheAsync();
    }

    private async Task<HttpClient> SignInAdminAsync()
    {
        var email = $"unplaced-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.True((await users.CreateAsync(user, "Test-Pass1!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Roles.Admin)).Succeeded);
        }

        var client = db.NewClient();
        var response = await PostFormAsync(client, "/Account/Login", new()
        {
            ["Email"] = email,
            ["Password"] = "Test-Pass1!"
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }
}
