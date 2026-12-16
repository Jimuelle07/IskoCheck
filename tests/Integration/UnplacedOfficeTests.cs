using System.Globalization;
using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class UnplacedOfficeTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Unknown_location_stays_on_board_and_can_be_placed_with_pin_tool()
    {
        using var admin = await SignInAdminAsync();
        using var anonymous = db.NewClient();
        var name = $"Unplaced office {Guid.NewGuid():N}";
        await db.ResetBoardCacheAsync();
        await anonymous.GetStringAsync("/Board/Cards");

        var response = await PostFormAsync(admin, "/Admin/Offices/Create", OfficeForm(name));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var office = await FindOfficeAsync(name);

        try
        {
            Assert.That(office.Building, Is.Null);
            Assert.That(office.Latitude, Is.Null);
            Assert.That(office.Longitude, Is.Null);
            Assert.That(office.IsActive, Is.True);
            var board = await anonymous.GetStringAsync("/Board/Cards");
            Assert.That(board, Does.Contain($"data-office=\"{name}\""));
            Assert.That(await anonymous.GetStringAsync($"/Board/Office/{office.Id}"), Does.Contain("No service windows listed yet."));
            using (var pins = JsonDocument.Parse(await anonymous.GetStringAsync("/Map/Pins")))
                Assert.That((pins.RootElement.EnumerateArray()).Any(p => p.GetProperty("officeId").GetInt32() == office.Id), Is.False);

            var listing = await admin.GetStringAsync("/Admin/Offices");
            var tbody = listing.IndexOf("<tbody", StringComparison.Ordinal);
            var rowStart = listing.IndexOf(name, tbody, StringComparison.Ordinal);
            Assert.That(rowStart >= 0, Is.True);
            var rowEnd = listing.IndexOf("</tr>", rowStart, StringComparison.Ordinal);
            var row = listing[listing.LastIndexOf("<tr", rowStart, StringComparison.Ordinal)..rowEnd];
            Assert.That(row, Does.Contain("Location not yet confirmed"));
            Assert.That(row, Does.Contain("Not on map"));
            var pinUrl = $"/Admin/Offices/{office.Id}/Pin";
            Assert.That(row, Does.Contain($"href=\"{pinUrl}\""));

            var pinPage = await admin.GetAsync(pinUrl);
            Assert.That(pinPage.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var html = await pinPage.Content.ReadAsStringAsync();
            var placed = await admin.PostAsync(pinUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, pinUrl),
                ["Latitude"] = CampusBounds.CenterLat.ToString(CultureInfo.InvariantCulture),
                ["Longitude"] = CampusBounds.CenterLng.ToString(CultureInfo.InvariantCulture)
            }));
            Assert.That(placed.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            var saved = await FindOfficeAsync(name);
            Assert.That(saved.Latitude, Is.EqualTo(CampusBounds.CenterLat));
            Assert.That(saved.Longitude, Is.EqualTo(CampusBounds.CenterLng));
            Assert.That(saved.Building, Is.Null);

            using var placedPins = JsonDocument.Parse(await anonymous.GetStringAsync("/Map/Pins"));
            var officePins = placedPins.RootElement.EnumerateArray().Where(p => p.GetProperty("officeId").GetInt32() == office.Id).ToList();
            Assert.That(officePins, Has.Exactly(1).Items);
            var pin = officePins[0];
            Assert.That(pin.GetProperty("lat").GetDecimal(), Is.EqualTo(CampusBounds.CenterLat));
            Assert.That(pin.GetProperty("lng").GetDecimal(), Is.EqualTo(CampusBounds.CenterLng));
        }
        finally
        {
            await DeleteOfficeAsync(office.Id);
        }
    }

    [TestCase("Latitude")]
    [TestCase("Longitude")]
    public async Task Create_rejects_a_single_coordinate(string coordinate)
    {
        using var admin = await SignInAdminAsync();
        var name = $"Partial location {Guid.NewGuid():N}";
        var fields = OfficeForm(name);
        fields[coordinate] = (coordinate == "Latitude" ? CampusBounds.CenterLat : CampusBounds.CenterLng)
            .ToString(CultureInfo.InvariantCulture);

        var response = await PostFormAsync(admin, "/Admin/Offices/Create", fields);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Enter both latitude and longitude, or leave both empty."));
        using var scope = db.Factory.Services.CreateScope();
        Assert.That(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Offices.AnyAsync(o => o.Name == name), Is.False);
    }

    [TestCase("Latitude")]
    [TestCase("Longitude")]
    public async Task Pin_requires_both_coordinates_even_when_office_is_unplaced(string missingCoordinate)
    {
        using var admin = await SignInAdminAsync();
        var name = $"Unplaced pin validation {Guid.NewGuid():N}";
        var created = await PostFormAsync(admin, "/Admin/Offices/Create", OfficeForm(name));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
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

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var saved = await FindOfficeAsync(name);
            Assert.That(saved.Latitude, Is.Null);
            Assert.That(saved.Longitude, Is.Null);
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
            Assert.That((await users.CreateAsync(user, "Test-Pass1!")).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, Roles.Admin)).Succeeded, Is.True);
        }

        var client = db.NewClient();
        var response = await PostFormAsync(client, "/Account/Login", new()
        {
            ["Email"] = email,
            ["Password"] = "Test-Pass1!"
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return client;
    }
}
