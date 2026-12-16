using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

public class StaffLandingTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestPassword = "Test-Pass1!";

    [TestCase(Roles.Admin, null, "/Admin/Status")]
    [TestCase(Roles.OfficeRep, null, "/Rep")]
    [TestCase(Roles.Admin, "/Admin/Settings", "/Admin/Settings")]
    [TestCase(Roles.Admin, "https://evil.example/", "/Admin/Status")]
    public async Task Login_RedirectsToLocalReturnUrlOrRoleLanding(string role, string? returnUrl, string destination)
    {
        using var client = db.NewClient();
        using var response = await LoginAsync(client, role, returnUrl);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.ToString(), Does.EndWith(destination));
    }

    [Test]
    public async Task DeactivatedAdmin_LosesAccessOnTheNextRequest()
    {
        const string email = "deactivated-admin@test.local";
        using var client = db.NewClient();
        using var login = await LoginAsync(client, Roles.Admin, email: email);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using var before = await client.GetAsync("/Admin/Settings");
        Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(email);
            Assert.That(user, Is.Not.Null);
            user!.IsActive = false;
            Assert.That((await users.UpdateAsync(user)).Succeeded, Is.True);
        }

        using var after = await client.GetAsync("/Admin/Settings");
        Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(after.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
    }

    [Test]
    public async Task LogoutGet_WhenSignedOut_ShowsFriendlySignedOutPage()
    {
        using var client = db.NewClient();
        using var response = await client.GetAsync("/Account/Logout");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain("You are signed out"));
        Assert.That(html, Does.Not.Contain("Something went wrong"));
    }

    [Test]
    public async Task LogoutGet_WhenSignedIn_AsksToConfirmAndKeepsSession()
    {
        using var client = db.NewClient();
        using var login = await LoginAsync(client, Roles.Admin);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using var page = await client.GetAsync("/Account/Logout");
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await page.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain("Log out?"));
        var token = AntiforgeryHelper.ExtractToken(html, "/Account/Logout");

        using var stillSignedIn = await client.GetAsync("/Admin/Status");
        Assert.That(stillSignedIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var logout = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = token
        }));
        Assert.That(logout.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        using var afterLogout = await client.GetAsync("/Admin/Status");
        Assert.That(afterLogout.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(afterLogout.Headers.Location!.ToString(), Does.Contain("/Account/Login"));
    }

    [Test]
    public async Task AdminWindows_LabelsOfficeFilterAndGroupsWindowsByOffice()
    {
        var first = await CreateOfficeWithWindowAsync();
        var second = await CreateOfficeWithWindowAsync();
        using var client = db.NewClient();
        using var login = await LoginAsync(client, Roles.Admin);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using var response = await client.GetAsync("/Admin/Windows");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain(">Office</label>"));
        Assert.That(html, Does.Not.Contain(">OfficeId</label>"));
        Assert.That(html, Does.Contain("aria-label=\"Windows\""));
        foreach (var (officeName, windowName) in new[] { first, second })
        {
            var header = $"<tr class=\"table-group\"><th colspan=\"2\" scope=\"colgroup\">{officeName}</th></tr>";
            Assert.That(html, Does.Contain(header));
            Assert.That(html.Split(header, StringSplitOptions.None).Length, Is.EqualTo(2));
            var groupStart = html.IndexOf(header, StringComparison.Ordinal) + header.Length;
            var nextGroup = html.IndexOf("<tr class=\"table-group\">", groupStart, StringComparison.Ordinal);
            var groupHtml = nextGroup < 0 ? html[groupStart..] : html[groupStart..nextGroup];
            Assert.That(groupHtml, Does.Contain(windowName));
        }
    }

    [Test]
    public async Task AdminOffices_DeactivateWarnsThatWindowsDisappearFromPublicBoard()
    {
        var (officeName, _) = await CreateOfficeWithWindowAsync();
        using var client = db.NewClient();
        using var login = await LoginAsync(client, Roles.Admin);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using var response = await client.GetAsync("/Admin/Offices");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain($"data-confirm=\"Deactivate {officeName}? Its windows disappear from the public board.\""));
    }

    private async Task<HttpResponseMessage> LoginAsync(HttpClient client, string role, string? returnUrl = null, string? email = null)
    {
        email ??= $"staff-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(user, TestPassword)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, role)).Succeeded, Is.True);
        }

        using var page = await client.GetAsync("/Account/Login");
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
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
