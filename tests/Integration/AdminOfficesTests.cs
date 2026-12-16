using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class AdminOfficesTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestPassword = "Test-Pass1!";

    [Test]
    public async Task Anonymous_request_redirects_to_login()
    {
        var client = NewClient();

        var response = await client.GetAsync("/Admin/Offices");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
    }

    [Test]
    public async Task Rep_receives_403()
    {
        var client = await SignedInClientAsync("OfficeRep");

        var response = await client.GetAsync("/Admin/Offices");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var denied = await client.GetAsync(response.Headers.Location);
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Post_without_antiforgery_token_is_rejected()
    {
        var client = await SignedInClientAsync("Admin");
        var id = await CreateOfficeRowAsync();

        var response = await client.PostAsync($"/Admin/Offices/Deactivate/{id}", new FormUrlEncodedContent([]));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await FindOfficeAsync(id))!.IsActive, Is.True);
    }

    [Test]
    public async Task Admin_creates_office_and_duplicate_name_is_rejected()
    {
        var client = await SignedInClientAsync("Admin");
        var name = $"Registrar {Guid.NewGuid():N}";

        var created = await PostFormAsync(client, "/Admin/Offices/Create", "/Admin/Offices/Create", OfficeForm(name));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var office = await FindOfficeByNameAsync(name);
        Assert.That(office, Is.Not.Null);
        Assert.That(office!.IsActive, Is.True);
        Assert.That(office.Latitude, Is.EqualTo(14.598100m));

        var duplicate = await PostFormAsync(client, "/Admin/Offices/Create", "/Admin/Offices/Create", OfficeForm(name.ToUpperInvariant()));
        Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await duplicate.Content.ReadAsStringAsync(), Does.Contain("An office with this name already exists."));
    }

    [Test]
    public async Task Admin_edit_rejects_out_of_range_latitude_and_saves_valid_changes()
    {
        var client = await SignedInClientAsync("Admin");
        var id = await CreateOfficeRowAsync();
        var newName = $"Cashier {Guid.NewGuid():N}";

        var bad = await PostFormAsync(client, $"/Admin/Offices/Edit/{id}", $"/Admin/Offices/Edit/{id}",
            OfficeForm(newName, latitude: "91"));
        Assert.That(bad.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await FindOfficeAsync(id))!.Name, Is.Not.EqualTo(newName));

        var good = await PostFormAsync(client, $"/Admin/Offices/Edit/{id}", $"/Admin/Offices/Edit/{id}",
            OfficeForm(newName));
        Assert.That(good.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That((await FindOfficeAsync(id))!.Name, Is.EqualTo(newName));
    }

    [Test]
    public async Task Deactivate_keeps_the_row_and_reactivate_restores_it()
    {
        var client = await SignedInClientAsync("Admin");
        var id = await CreateOfficeRowAsync();

        var off = await PostFormAsync(client, "/Admin/Offices", $"/Admin/Offices/Deactivate/{id}", []);
        Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var row = await FindOfficeAsync(id);
        Assert.That(row, Is.Not.Null);
        Assert.That(row!.IsActive, Is.False);

        var list = await (await client.GetAsync("/Admin/Offices")).Content.ReadAsStringAsync();
        Assert.That(list, Does.Contain(row!.Name));

        var on = await PostFormAsync(client, "/Admin/Offices", $"/Admin/Offices/Reactivate/{id}", []);
        Assert.That(on.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That((await FindOfficeAsync(id))!.IsActive, Is.True);
    }

    [Test]
    public async Task Admin_created_office_without_windows_appears_immediately_on_cached_board()
    {
        using var admin = await SignedInClientAsync("Admin");
        using var anonymous = NewClient();
        var name = $"Empty office {Guid.NewGuid():N}";
        await db.ResetBoardCacheAsync();
        var before = await anonymous.GetStringAsync("/Board/Cards");
        Assert.That(before, Does.Not.Contain(name));

        var created = await PostFormAsync(admin, "/Admin/Offices/Create", "/Admin/Offices/Create", OfficeForm(name));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var after = await anonymous.GetStringAsync("/Board/Cards");
        var marker = $"data-office=\"{name}\"";
        var start = after.IndexOf(marker, StringComparison.Ordinal);
        Assert.That(start >= 0, Is.True, "The newly created office is missing from the board.");
        var end = after.IndexOf("</section>", start, StringComparison.Ordinal);
        var group = after[start..end];
        Assert.That(group, Does.Contain("0 windows"));
        var office = (await FindOfficeByNameAsync(name))!;
        Assert.That(await anonymous.GetStringAsync($"/Board/Office/{office.Id}"), Does.Contain("No service windows listed yet."));
        Assert.That(group, Does.Not.Contain("window-card"));
        Assert.That(after, Does.Not.Contain("No offices are on the board yet."));
    }

    [Test]
    public async Task Deactivated_office_without_windows_disappears_immediately_from_cached_board()
    {
        using var admin = await SignedInClientAsync("Admin");
        using var anonymous = NewClient();
        var id = await CreateOfficeRowAsync();
        var office = (await FindOfficeAsync(id))!;
        await db.ResetBoardCacheAsync();
        var before = await anonymous.GetStringAsync("/Board/Cards");
        Assert.That(before, Does.Contain($"data-office=\"{office.Name}\""));

        var response = await PostFormAsync(admin, "/Admin/Offices", $"/Admin/Offices/Deactivate/{id}", []);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var after = await anonymous.GetStringAsync("/Board/Cards");
        Assert.That(after, Does.Not.Contain($"data-office=\"{office.Name}\""));
    }

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static Dictionary<string, string> OfficeForm(string name, string latitude = "14.598100") => new()
    {
        ["Name"] = name,
        ["Kind"] = ((int)OfficeKind.Registrar).ToString(),
        ["Building"] = "Main Building",
        ["Latitude"] = latitude,
        ["Longitude"] = "121.011200",
        ["SortOrder"] = "1"
    };

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string formPage, string postUrl, Dictionary<string, string> fields)
    {
        var html = await (await client.GetAsync(formPage)).Content.ReadAsStringAsync();
        fields[AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, formPage);
        return await client.PostAsync(postUrl, new FormUrlEncodedContent(fields));
    }

    private async Task<HttpClient> SignedInClientAsync(string role)
    {
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(user, TestPassword)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, role)).Succeeded, Is.True);
        }

        var client = NewClient();
        var login = await PostFormAsync(client, "/Account/Login", "/Account/Login",
            new() { ["Email"] = email, ["Password"] = TestPassword });
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return client;
    }

    private async Task<int> CreateOfficeRowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office
        {
            Name = $"Office {Guid.NewGuid():N}",
            Kind = OfficeKind.Other,
            Building = "Annex",
            Latitude = 14.5979m,
            Longitude = 121.0085m,
            IsActive = true
        };
        ctx.Offices.Add(office);
        await ctx.SaveChangesAsync();
        return office.Id;
    }

    private async Task<Office?> FindOfficeAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id);
    }

    private async Task<Office?> FindOfficeByNameAsync(string name)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Name == name);
    }
}
