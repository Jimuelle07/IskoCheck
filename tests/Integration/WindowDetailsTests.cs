using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using IskoCheck.Web.Middleware;

public class WindowDetailsTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Details_AnonymousVisitor_RendersFormsAndLogsWindowView()
    {
        var windowId = await CreateActiveWindowAsync();
        var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync($"/Window/{windowId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(html, Does.Contain("Official status"));
        Assert.That(html, Does.Contain("id=\"live-student-report\""));
        Assert.That(html, Does.Contain("No official post yet"));
        Assert.That(html, Does.Contain("No recent student reports"));
        Assert.That(html, Does.Contain("Short"));
        Assert.That(html, Does.Contain("Moderate"));
        Assert.That(html, Does.Contain("Long"));
        Assert.That(html, Does.Contain("Not moving"));
        Assert.That(html, Does.Contain("Went today: matched"));
        Assert.That(html, Does.Contain("Went today: didn’t match"));
        Assert.That(html, Does.Contain("WentLater"));
        var mainStart = html.IndexOf("<main", StringComparison.Ordinal);
        var mainEnd = html.IndexOf("</main>", mainStart, StringComparison.Ordinal);
        var mainHtml = html[mainStart..mainEnd];
        Assert.That(CountOccurrences(mainHtml, "name=\"__RequestVerificationToken\""), Is.EqualTo(3));
        Assert.That(html, Does.Not.Contain("PostedByUserId"));
        Assert.That(html, Does.Not.Contain("@test.local"));

        var setCookie = response.Headers.GetValues("Set-Cookie").Single(value =>
            value.StartsWith($"{DeviceIdMiddleware.CookieName}=", StringComparison.Ordinal));
        var deviceId = setCookie.Split(';', 2)[0].Split('=', 2)[1];
        var now = db.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var today = db.Factory.Services.GetRequiredService<ClockService>().Today();

        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var usage = await context.UsageEvents.SingleAsync(e => e.ServiceWindowId == windowId);
        Assert.That(usage.Type, Is.EqualTo(UsageEventType.WindowViewed));
        Assert.That(usage.DeviceHash, Is.EqualTo(DeviceHasher.Compute(deviceId, "test-salt")));
        Assert.That(usage.ServiceDate, Is.EqualTo(today));
        Assert.That(usage.CreatedAtUtc, Is.EqualTo(now));
    }

    [Test]
    public async Task Details_UnknownWindow_ReturnsNotFoundWithoutLoggingView()
    {
        var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/Window/2147483647");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.That(html, Does.Contain("We can’t find that page"));
        Assert.That(html, Does.Contain("Back to the board"));
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await context.UsageEvents.AnyAsync(e => e.ServiceWindowId == int.MaxValue), Is.False);
    }

    private async Task<int> CreateActiveWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new Office
        {
            Name = $"Window details test office {Guid.NewGuid():N}",
            Kind = OfficeKind.Registrar,
            Building = "Main",
            Latitude = 14.5979m,
            Longitude = 121.0085m,
            IsActive = true
        };
        var window = new ServiceWindow
        {
            Office = office,
            Name = $"Window details test {Guid.NewGuid():N}",
            RoleLabel = "Registrar window rep",
            IsActive = true
        };
        context.ServiceWindows.Add(window);
        await context.SaveChangesAsync();
        return window.Id;
    }

    [Test]
    public async Task WindowDetails_ShowsReportAndConfirmationForms()
    {
        var windowId = await CreateActiveWindowAsync();

        var html = await db.NewClient().GetStringAsync($"/Window/{windowId}");

        var report = FormFor(html, $"/Window/{windowId}/QueueReport");
        foreach (var level in new[] { "Short", "Moderate", "Long", "NotMoving" })
            Assert.That(report, Does.Contain($"value=\"{level}\""));

        var confirmation = FormFor(html, $"/Window/{windowId}/Confirmation");
        Assert.That(confirmation, Does.Contain("name=\"Matched\" value=\"true\""));
        Assert.That(confirmation, Does.Contain("name=\"Matched\" value=\"false\""));
        Assert.That(confirmation, Does.Contain("class=\"cf-turnstile\""));

        var decision = FormFor(html, $"/Window/{windowId}/Decision");
        foreach (var value in new[] { "Went", "DidNotGo", "WentLater" })
            Assert.That(decision, Does.Contain($"name=\"Value\" value=\"{value}\""));

        foreach (var form in new[] { report, confirmation, decision })
            Assert.That(form, Does.Contain($"name=\"{AntiforgeryHelper.FieldName}\""));
    }

    // The markup of the one form that posts to this action.
    private static string FormFor(string html, string action)
    {
        var start = html.IndexOf($"action=\"{action}\"", StringComparison.Ordinal);
        Assert.That(start >= 0, Is.True, $"No form posts to {action}.");
        var end = html.IndexOf("</form>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    private static int CountOccurrences(string value, string search)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(search, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += search.Length;
        }
        return count;
    }
}
