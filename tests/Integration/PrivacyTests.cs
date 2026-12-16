using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

public class PrivacyTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestPassword = "Test-Pass1!";
    private const string RoleLabel = "Registrar window rep";

    [Test]
    public async Task PublicPages_NeverContainRepEmailOrName()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var localPart = $"maria.santos.{suffix}";
        var email = $"{localPart}@pup.edu.ph";

        int windowId;
        int officeId;
        string userId;

        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var office = new Office
            {
                Name = $"Privacy Office {suffix}",
                Kind = OfficeKind.Registrar,
                Building = "Main",
                Latitude = 14.5966m,
                Longitude = 121.0107m,
                IsActive = true
            };
            var window = new ServiceWindow
            {
                Office = office,
                Name = $"Privacy Window {suffix}",
                RoleLabel = RoleLabel,
                IsActive = true
            };
            ctx.ServiceWindows.Add(window);
            await ctx.SaveChangesAsync();
            windowId = window.Id;
            officeId = office.Id;

            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                IsActive = true
            };
            Assert.That((await users.CreateAsync(user, TestPassword)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, Roles.OfficeRep)).Succeeded, Is.True);
            userId = user.Id;

            ctx.RepWindowAssignments.Add(new RepWindowAssignment
            {
                UserId = userId,
                ServiceWindowId = windowId
            });
            await ctx.SaveChangesAsync();
        }

        // Sign in as the rep and post a status through the real HTTP pipeline.
        var repClient = db.NewClient();
        var loginPage = await (await repClient.GetAsync("/Account/Login")).Content.ReadAsStringAsync();
        var loginResponse = await repClient.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = TestPassword,
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(loginPage, "/Account/Login")
        }));
        Assert.That(loginResponse.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var repPage = await (await repClient.GetAsync("/Rep")).Content.ReadAsStringAsync();
        var postResponse = await repClient.PostAsync("/Rep/Status/Post", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ServiceWindowId"] = windowId.ToString(),
            ["State"] = "Open",
            ["Note"] = "Serving regular requests",
            [AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(repPage, "/Rep")
        }));
        Assert.That(postResponse.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        // Inspect all public endpoints as an anonymous visitor.
        var anonClient = db.NewClient();
        var endpoints = new[]
        {
            "/",
            "/Board/Cards",
            $"/Board/Office/{officeId}",
            $"/Window/{windowId}",
            "/Map",
            "/Map/Pins"
        };

        var payloads = new Dictionary<string, string>();
        foreach (var path in endpoints)
        {
            var response = await anonClient.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var body = await response.Content.ReadAsStringAsync();
            payloads[path] = body;

            Assert.That(body, Does.Not.Contain(email).IgnoreCase);
            Assert.That(body, Does.Not.Contain(localPart).IgnoreCase);
            Assert.That(body, Does.Not.Contain(userId).IgnoreCase);
            Assert.That(body, Does.Not.Contain("PostedByUserId").IgnoreCase);
        }

        var expectedSource = $"Official office · {RoleLabel}";
        Assert.That(payloads[$"/Board/Office/{officeId}"], Does.Contain(expectedSource));
        Assert.That(payloads[$"/Window/{windowId}"], Does.Contain(expectedSource));

        using var doc = JsonDocument.Parse(payloads["/Map/Pins"]);
        var windowSources = doc.RootElement.EnumerateArray()
            .SelectMany(p => p.GetProperty("windows").EnumerateArray())
            .Where(w => w.GetProperty("id").GetInt32() == windowId)
            .Select(w => w.GetProperty("source").GetString())
            .ToList();
        Assert.That(windowSources, Is.EqualTo([expectedSource]));
    }
}
