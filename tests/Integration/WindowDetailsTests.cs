using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using IskoCheck.Web.Middleware;

[Collection("Integration")]
public class WindowDetailsTests(DatabaseFixture db)
{
    [Fact]
    public async Task Details_AnonymousVisitor_RendersFormsAndLogsWindowView()
    {
        var windowId = await CreateActiveWindowAsync();
        var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync($"/Window/{windowId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Official status", html);
        Assert.Contains("id=\"live-student-report\"", html);
        Assert.Contains("No official post yet", html);
        Assert.Contains("No recent student reports", html);
        Assert.Contains("Short", html);
        Assert.Contains("Moderate", html);
        Assert.Contains("Long", html);
        Assert.Contains("Not moving", html);
        Assert.Contains("Went today: matched", html);
        Assert.Contains("Went today: didn’t match", html);
        Assert.Contains("WentLater", html);
        var mainStart = html.IndexOf("<main", StringComparison.Ordinal);
        var mainEnd = html.IndexOf("</main>", mainStart, StringComparison.Ordinal);
        var mainHtml = html[mainStart..mainEnd];
        Assert.Equal(3, CountOccurrences(mainHtml, "name=\"__RequestVerificationToken\""));
        Assert.DoesNotContain("PostedByUserId", html);
        Assert.DoesNotContain("@test.local", html);

        var setCookie = response.Headers.GetValues("Set-Cookie").Single(value =>
            value.StartsWith($"{DeviceIdMiddleware.CookieName}=", StringComparison.Ordinal));
        var deviceId = setCookie.Split(';', 2)[0].Split('=', 2)[1];
        var now = db.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var today = db.Factory.Services.GetRequiredService<ClockService>().Today();

        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var usage = await context.UsageEvents.SingleAsync(e => e.ServiceWindowId == windowId);
        Assert.Equal(UsageEventType.WindowViewed, usage.Type);
        Assert.Equal(DeviceHasher.Compute(deviceId, "test-salt"), usage.DeviceHash);
        Assert.Equal(today, usage.ServiceDate);
        Assert.Equal(now, usage.CreatedAtUtc);
    }

    [Fact]
    public async Task Details_UnknownWindow_ReturnsNotFoundWithoutLoggingView()
    {
        var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/Window/2147483647");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("We can’t find that page", html);
        Assert.Contains("Back to the board", html);
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.UsageEvents.AnyAsync(e => e.ServiceWindowId == int.MaxValue));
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

    [Fact]
    public async Task WindowDetails_ShowsReportAndConfirmationForms()
    {
        var windowId = await CreateActiveWindowAsync();

        var html = await db.NewClient().GetStringAsync($"/Window/{windowId}");

        var report = FormFor(html, $"/Window/{windowId}/QueueReport");
        foreach (var level in new[] { "Short", "Moderate", "Long", "NotMoving" })
            Assert.Contains($"value=\"{level}\"", report);

        var confirmation = FormFor(html, $"/Window/{windowId}/Confirmation");
        Assert.Contains("name=\"Matched\" value=\"true\"", confirmation);
        Assert.Contains("name=\"Matched\" value=\"false\"", confirmation);
        Assert.Contains("class=\"cf-turnstile\"", confirmation);

        var decision = FormFor(html, $"/Window/{windowId}/Decision");
        foreach (var value in new[] { "Went", "DidNotGo", "WentLater" })
            Assert.Contains($"name=\"Value\" value=\"{value}\"", decision);

        foreach (var form in new[] { report, confirmation, decision })
            Assert.Contains($"name=\"{AntiforgeryHelper.FieldName}\"", form);
    }

    // The markup of the one form that posts to this action.
    private static string FormFor(string html, string action)
    {
        var start = html.IndexOf($"action=\"{action}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No form posts to {action}.");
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
