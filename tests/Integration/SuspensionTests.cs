using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class SuspensionTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestPassword = "Test-Pass1!";
    private const string RoleLabel = "Registrar window rep";

    [Test]
    public async Task Board_ActiveSuspension_ShowsBannerAboveCards()
    {
        var nowUtc = db.Clock.GetUtcNow().UtcDateTime;
        var today = db.Factory.Services.GetRequiredService<ClockService>().Today();
        var suffix = Guid.NewGuid().ToString("N");

        var windowId = await CreateActiveWindowWithOpenPostAsync(suffix, nowUtc, today);
        var suspension = await CreateSuspensionAsync(new Suspension
        {
            SourceKind = SuspensionSource.DepEd,
            Type = SuspensionType.Classes,
            Title = $"DepEd Manila All Levels Suspension {suffix}",
            SourceUrl = $"https://www.deped.gov.ph/test-suspension-{suffix}",
            ExternalId = $"{Guid.NewGuid():N}{Guid.NewGuid():N}",
            StartsAtUtc = nowUtc.AddHours(-1),
            EndsAtUtc = nowUtc.AddHours(4),
            PublishedAtUtc = nowUtc.AddMinutes(-10),
            IngestedAtUtc = nowUtc,
            Origin = SuspensionOrigin.AutoIngested
        });

        try
        {
            var client = db.NewClient();
            var response = await client.GetAsync("/");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var html = await response.Content.ReadAsStringAsync();

            var bannerIndex = html.IndexOf("<section class=\"suspension-banner ic-toast\"", StringComparison.Ordinal);
            var cardsIndex = html.IndexOf("<section class=\"office-group\"", StringComparison.Ordinal);
            Assert.That(bannerIndex >= 0, Is.True, "Expected suspension banner on board.");
            Assert.That(cardsIndex > bannerIndex, Is.True, "Expected suspension banner before office cards.");

            var bannerHtml = html[bannerIndex..cardsIndex];
            Assert.That(bannerHtml, Does.Contain("Official suspension · DepEd"));
            Assert.That(bannerHtml, Does.Contain(suspension.Title));
            Assert.That(bannerHtml, Does.Contain("10 min ago"));
            Assert.That(bannerHtml, Does.Contain($"href=\"{suspension.SourceUrl}\""));

            int officeId;
            using (var scope = db.Factory.Services.CreateScope())
            {
                officeId = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                    .ServiceWindows.Where(w => w.Id == windowId).Select(w => w.OfficeId).SingleAsync();
            }
            await db.ResetBoardCacheAsync();
            html = await client.GetStringAsync($"/Board/Office/{officeId}");

            Assert.That(html, Does.Not.Contain("window-card state-open"));
            Assert.That(html, Does.Not.Contain("window-card state-limited"));
            Assert.That(html, Does.Not.Contain("<p class=\"office-state\">Open</p>"));
            Assert.That(html, Does.Not.Contain("<p class=\"office-state\">Limited</p>"));
            Assert.That(html, Does.Contain($"data-window-id=\"{windowId}\""));
            Assert.That(html, Does.Contain("Suspended (official)"));
        }
        finally
        {
            await DeleteSuspensionAsync(suspension.Id);
        }
    }

    [Test]
    public async Task Suspensions_NoEditOrDeleteRoutes()
    {
        var nowUtc = db.Clock.GetUtcNow().UtcDateTime;
        var suffix = Guid.NewGuid().ToString("N");
        var suspension = await CreateSuspensionAsync(new Suspension
        {
            SourceKind = SuspensionSource.DepEd,
            Type = SuspensionType.Classes,
            Title = $"Immutable Suspension {suffix}",
            SourceUrl = $"https://www.deped.gov.ph/immutable-{suffix}",
            ExternalId = $"{Guid.NewGuid():N}{Guid.NewGuid():N}",
            StartsAtUtc = nowUtc.AddHours(-1),
            EndsAtUtc = nowUtc.AddHours(4),
            PublishedAtUtc = nowUtc.AddMinutes(-15),
            IngestedAtUtc = nowUtc,
            Origin = SuspensionOrigin.AutoIngested
        });

        try
        {
            var client = await SignedInAdminClientAsync();

            foreach (var path in new[]
            {
                $"/Admin/Suspensions/Edit/{suspension.Id}",
                $"/Admin/Suspensions/Delete/{suspension.Id}"
            })
            {
                var getResponse = await client.GetAsync(path);
                AssertDisallowedRoute(getResponse.StatusCode, "GET", path);

                var postResponse = await client.PostAsync(path, new FormUrlEncodedContent([]));
                AssertDisallowedRoute(postResponse.StatusCode, "POST", path);
            }

            var reloaded = await FindSuspensionAsync(suspension.Id);
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Title, Is.EqualTo(suspension.Title));
            Assert.That(reloaded!.SourceUrl, Is.EqualTo(suspension.SourceUrl));
            Assert.That(reloaded!.StartsAtUtc, Is.EqualTo(suspension.StartsAtUtc));
            Assert.That(reloaded!.EndsAtUtc, Is.EqualTo(suspension.EndsAtUtc));
            Assert.That(reloaded!.Origin, Is.EqualTo(suspension.Origin));

            var indexResponse = await client.GetAsync("/Admin/Suspensions");
            Assert.That(indexResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var indexHtml = await indexResponse.Content.ReadAsStringAsync();
            Assert.That(indexHtml, Does.Not.Contain("/Admin/Suspensions/Edit").IgnoreCase);
            Assert.That(indexHtml, Does.Not.Contain("/Admin/Suspensions/Delete").IgnoreCase);
        }
        finally
        {
            await DeleteSuspensionAsync(suspension.Id);
        }
    }

    private static void AssertDisallowedRoute(HttpStatusCode statusCode, string method, string path)
    {
        Assert.That(statusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, Is.True, $"Expected 404 or 405 for {method} {path}, got {(int)statusCode} ({statusCode}).");
    }

    private async Task<int> CreateActiveWindowWithOpenPostAsync(string suffix, DateTime nowUtc, DateOnly today)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var repId = await ctx.Users.Select(u => u.Id).FirstOrDefaultAsync();
        if (repId is null)
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"rep-{suffix}@test.local";
            var rep = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(rep, TestPassword)).Succeeded, Is.True);
            repId = rep.Id;
        }

        var office = new Office
        {
            Name = $"Suspension Office {suffix}",
            Kind = OfficeKind.Registrar,
            Building = "Main Building",
            Latitude = 14.598100m,
            Longitude = 121.011200m,
            IsActive = true
        };
        var window = new ServiceWindow
        {
            Office = office,
            Name = $"Window 1 - {suffix}",
            RoleLabel = RoleLabel,
            IsActive = true
        };
        ctx.ServiceWindows.Add(window);
        await ctx.SaveChangesAsync();

        ctx.OfficeStatuses.Add(new OfficeStatus
        {
            ServiceWindowId = window.Id,
            State = WindowState.Open,
            PostedAtUtc = nowUtc,
            ServiceDate = today,
            PostedByUserId = repId,
            RoleLabelSnapshot = RoleLabel
        });
        await ctx.SaveChangesAsync();

        return window.Id;
    }

    private async Task<HttpClient> SignedInAdminClientAsync()
    {
        var email = $"admin-{Guid.NewGuid():N}@test.local";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.That((await users.CreateAsync(user, TestPassword)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, "Admin")).Succeeded, Is.True);
        }

        var client = db.NewClient();
        var loginPageHtml = await (await client.GetAsync("/Account/Login")).Content.ReadAsStringAsync();
        var token = AntiforgeryHelper.ExtractToken(loginPageHtml, "/Account/Login");
        var login = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = TestPassword,
            [AntiforgeryHelper.FieldName] = token
        }));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return client;
    }

    private async Task<Suspension> CreateSuspensionAsync(Suspension suspension)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.Suspensions.Add(suspension);
        await ctx.SaveChangesAsync();
        return suspension;
    }

    private async Task<Suspension?> FindSuspensionAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Suspensions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
    }

    private async Task DeleteSuspensionAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Suspensions.Where(s => s.Id == id).ExecuteDeleteAsync();
    }
}
