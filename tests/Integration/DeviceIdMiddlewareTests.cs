using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using IskoCheck.Web.Middleware;

public class DeviceIdMiddlewareTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string TestSalt = "test-salt";

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static List<SetCookieHeaderValue> DeviceCookies(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(HeaderNames.SetCookie, out var values))
        {
            return new List<SetCookieHeaderValue>();
        }

        return SetCookieHeaderValue.ParseList(values.ToList())
            .Where(c => c.Name.Equals(DeviceIdMiddleware.CookieName, StringComparison.Ordinal))
            .ToList();
    }

    private static HttpRequestMessage RequestWithDevice(string path, string deviceId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(HeaderNames.Cookie, $"{DeviceIdMiddleware.CookieName}={deviceId}");
        return request;
    }

    [Test]
    public async Task FirstRequest_WithoutCookie_IssuesIcDidWithTheDocumentedOptions()
    {
        var response = await NewClient().GetAsync("/Account/Login");

        var cookies = DeviceCookies(response);
        Assert.That(cookies, Has.Exactly(1).Items);
        var cookie = cookies.Single();
        Assert.That(Guid.TryParse(cookie.Value.Value, out _), Is.True);
        Assert.That(cookie.HttpOnly, Is.True);
        Assert.That(cookie.SameSite, Is.EqualTo(Microsoft.Net.Http.Headers.SameSiteMode.Lax));
        Assert.That(cookie.Path.Value, Is.EqualTo("/"));

        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        var drift = (cookie.Expires!.Value - time.GetUtcNow().AddDays(365)).Duration();
        Assert.That(drift < TimeSpan.FromMinutes(1), Is.True);
    }

    [Test]
    public async Task RequestWithIcDid_ReusesItAndIssuesNoSecondCookie()
    {
        var response = await NewClient().SendAsync(RequestWithDevice("/Account/Login", "existing-device"));

        response.EnsureSuccessStatusCode();
        Assert.That(DeviceCookies(response), Is.Empty);
    }

    [Test]
    public async Task StaticFile_GetsNoDeviceCookie()
    {
        var response = await NewClient().GetAsync("/css/site.css");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(DeviceCookies(response), Is.Empty);
    }

    [Test]
    public async Task BoardIndex_WritesOneBoardViewedEventWithTheSaltedHash()
    {
        var deviceId = Guid.NewGuid().ToString();
        var expectedHash = DeviceHasher.Compute(deviceId, TestSalt);

        var response = await NewClient().SendAsync(RequestWithDevice("/", deviceId));
        response.EnsureSuccessStatusCode();

        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var events = await ctx.UsageEvents.AsNoTracking()
            .Where(e => e.DeviceHash == expectedHash)
            .ToListAsync();

        Assert.That(events, Has.Exactly(1).Items);
        var row = events.Single();
        var clock = scope.ServiceProvider.GetRequiredService<ClockService>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        Assert.That(row.Type, Is.EqualTo(UsageEventType.BoardViewed));
        Assert.That(row.DeviceHash.Length, Is.EqualTo(64));
        Assert.That(row.DeviceHash, Is.Not.EqualTo(deviceId));
        Assert.That(row.ServiceDate, Is.EqualTo(clock.Today()));
        Assert.That(row.CreatedAtUtc, Is.EqualTo(time.GetUtcNow().UtcDateTime));
    }

    [Test]
    public async Task BoardCards_WritesNoUsageEvent()
    {
        var deviceId = Guid.NewGuid().ToString();
        var expectedHash = DeviceHasher.Compute(deviceId, TestSalt);

        var response = await NewClient().SendAsync(RequestWithDevice("/Board/Cards", deviceId));
        response.EnsureSuccessStatusCode();

        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await ctx.UsageEvents.AnyAsync(e => e.DeviceHash == expectedHash), Is.False);
    }
}