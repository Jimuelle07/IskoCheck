using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class AdminOfficesTests(DatabaseFixture db)
{
    private const string TestPassword = "Test-Pass1!";

    [Fact]
    public async Task Anonymous_request_redirects_to_login()
    {
        var client = NewClient();

        var response = await client.GetAsync("/Admin/Offices");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Rep_receives_403()
    {
        var client = await SignedInClientAsync("OfficeRep");

        var response = await client.GetAsync("/Admin/Offices");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var denied = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Post_without_antiforgery_token_is_rejected()
    {
        var client = await SignedInClientAsync("Admin");
        var id = await CreateOfficeRowAsync();

        var response = await client.PostAsync($"/Admin/Offices/Deactivate/{id}", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await FindOfficeAsync(id))!.IsActive);
    }

    [Fact]
    public async Task Admin_creates_office_and_duplicate_name_is_rejected()
    {
        var client = await SignedInClientAsync("Admin");
        var name = $"Registrar {Guid.NewGuid():N}";

        var created = await PostFormAsync(client, "/Admin/Offices/Create", "/Admin/Offices/Create", OfficeForm(name));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        var office = await FindOfficeByNameAsync(name);
        Assert.NotNull(office);
        Assert.True(office.IsActive);
        Assert.Equal(14.598100m, office.Latitude);

        var duplicate = await PostFormAsync(client, "/Admin/Offices/Create", "/Admin/Offices/Create", OfficeForm(name.ToUpperInvariant()));
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains("An office with this name already exists.", await duplicate.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_edit_rejects_out_of_range_latitude_and_saves_valid_changes()
    {
        var client = await SignedInClientAsync("Admin");
        var id = await CreateOfficeRowAsync();
        var newName = $"Cashier {Guid.NewGuid():N}";

        var bad = await PostFormAsync(client, $"/Admin/Offices/Edit/{id}", $"/Admin/Offices/Edit/{id}",
            OfficeForm(newName, latitude: "91"));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.NotEqual(newName, (await FindOfficeAsync(id))!.Name);

        var good = await PostFormAsync(client, $"/Admin/Offices/Edit/{id}", $"/Admin/Offices/Edit/{id}",
            OfficeForm(newName));
        Assert.Equal(HttpStatusCode.Redirect, good.StatusCode);
        Assert.Equal(newName, (await FindOfficeAsync(id))!.Name);
    }

    [Fact]
    public async Task Deactivate_keeps_the_row_and_reactivate_restores_it()
    {
        var client = await SignedInClientAsync("Admin");
        var id = await CreateOfficeRowAsync();

        var off = await PostFormAsync(client, "/Admin/Offices", $"/Admin/Offices/Deactivate/{id}", []);
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        var row = await FindOfficeAsync(id);
        Assert.NotNull(row);
        Assert.False(row.IsActive);

        var list = await (await client.GetAsync("/Admin/Offices")).Content.ReadAsStringAsync();
        Assert.Contains(row.Name, list);

        var on = await PostFormAsync(client, "/Admin/Offices", $"/Admin/Offices/Reactivate/{id}", []);
        Assert.Equal(HttpStatusCode.Redirect, on.StatusCode);
        Assert.True((await FindOfficeAsync(id))!.IsActive);
    }

    [Fact]
    public async Task Admin_created_office_without_windows_appears_immediately_on_cached_board()
    {
        using var admin = await SignedInClientAsync("Admin");
        using var anonymous = NewClient();
        var name = $"Empty office {Guid.NewGuid():N}";
        await db.ResetBoardCacheAsync();
        var before = await anonymous.GetStringAsync("/Board/Cards");
        Assert.DoesNotContain(name, before);

        var created = await PostFormAsync(admin, "/Admin/Offices/Create", "/Admin/Offices/Create", OfficeForm(name));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        var after = await anonymous.GetStringAsync("/Board/Cards");
        var marker = $"data-office=\"{name}\"";
        var start = after.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "The newly created office is missing from the board.");
        var end = after.IndexOf("</section>", start, StringComparison.Ordinal);
        var group = after[start..end];
        Assert.Contains("0 windows", group);
        var office = (await FindOfficeByNameAsync(name))!;
        Assert.Contains("No service windows listed yet.", await anonymous.GetStringAsync($"/Board/Office/{office.Id}"));
        Assert.DoesNotContain("window-card", group);
        Assert.DoesNotContain("No offices are on the board yet.", after);
    }

    [Fact]
    public async Task Deactivated_office_without_windows_disappears_immediately_from_cached_board()
    {
        using var admin = await SignedInClientAsync("Admin");
        using var anonymous = NewClient();
        var id = await CreateOfficeRowAsync();
        var office = (await FindOfficeAsync(id))!;
        await db.ResetBoardCacheAsync();
        var before = await anonymous.GetStringAsync("/Board/Cards");
        Assert.Contains($"data-office=\"{office.Name}\"", before);

        var response = await PostFormAsync(admin, "/Admin/Offices", $"/Admin/Offices/Deactivate/{id}", []);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var after = await anonymous.GetStringAsync("/Board/Cards");
        Assert.DoesNotContain($"data-office=\"{office.Name}\"", after);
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
            Assert.True((await users.CreateAsync(user, TestPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }

        var client = NewClient();
        var login = await PostFormAsync(client, "/Account/Login", "/Account/Login",
            new() { ["Email"] = email, ["Password"] = TestPassword });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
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
