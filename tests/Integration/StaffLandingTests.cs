using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class StaffLandingTests(DatabaseFixture db)
{
    private const string TestPassword = "Test-Pass1!";

    [Theory]
    [InlineData(Roles.Admin, null, "/Admin/Offices")]
    [InlineData(Roles.OfficeRep, null, "/Rep")]
    [InlineData(Roles.Admin, "/Admin/Settings", "/Admin/Settings")]
    [InlineData(Roles.Admin, "https://evil.example/", "/Admin/Offices")]
    public async Task Login_RedirectsToLocalReturnUrlOrRoleLanding(string role, string? returnUrl, string destination)
    {
        using var client = db.NewClient();
        using var response = await LoginAsync(client, role, returnUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith(destination, response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task AdminWindows_LabelsOfficeFilterAndGroupsWindowsByOffice()
    {
        var first = await CreateOfficeWithWindowAsync();
        var second = await CreateOfficeWithWindowAsync();
        using var client = db.NewClient();
        using var login = await LoginAsync(client, Roles.Admin);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        using var response = await client.GetAsync("/Admin/Windows");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(">Office</label>", html);
        Assert.DoesNotContain(">OfficeId</label>", html);
        Assert.Contains("aria-label=\"Windows\"", html);
        foreach (var (officeName, windowName) in new[] { first, second })
        {
            var header = $"<tr class=\"table-group\"><th colspan=\"2\" scope=\"colgroup\">{officeName}</th></tr>";
            Assert.Contains(header, html);
            Assert.Equal(2, html.Split(header, StringSplitOptions.None).Length);
            var groupStart = html.IndexOf(header, StringComparison.Ordinal) + header.Length;
            var nextGroup = html.IndexOf("<tr class=\"table-group\">", groupStart, StringComparison.Ordinal);
            var groupHtml = nextGroup < 0 ? html[groupStart..] : html[groupStart..nextGroup];
            Assert.Contains(windowName, groupHtml);
        }
    }

    [Fact]
    public async Task AdminOffices_DeactivateWarnsThatWindowsDisappearFromPublicBoard()
    {
        var (officeName, _) = await CreateOfficeWithWindowAsync();
        using var client = db.NewClient();
        using var login = await LoginAsync(client, Roles.Admin);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        using var response = await client.GetAsync("/Admin/Offices");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains($"data-confirm=\"Deactivate {officeName}? Its windows disappear from the public board.\"", html);
    }

    private async Task<HttpResponseMessage> LoginAsync(HttpClient client, string role, string? returnUrl = null)
    {
        var email = $"staff-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.True((await users.CreateAsync(user, TestPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }

        using var page = await client.GetAsync("/Account/Login");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        var fields = new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = TestPassword,
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, "/Account/Login")
        };
        if (returnUrl is not null)
            fields["ReturnUrl"] = returnUrl;
        return await client.PostAsync("/Account/Login", new FormUrlEncodedContent(fields));
    }

    private async Task<(string OfficeName, string WindowName)> CreateOfficeWithWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var office = new Office
        {
            Name = $"Staff Office {suffix}",
            Kind = OfficeKind.Other,
            Building = "Annex",
            Latitude = 14.5979m,
            Longitude = 121.0085m,
            IsActive = true
        };
        var window = new ServiceWindow
        {
            Office = office,
            Name = $"Staff Window {suffix}",
            RoleLabel = "Staff window rep",
            IsActive = true
        };
        ctx.ServiceWindows.Add(window);
        await ctx.SaveChangesAsync();
        return (office.Name, window.Name);
    }
}
