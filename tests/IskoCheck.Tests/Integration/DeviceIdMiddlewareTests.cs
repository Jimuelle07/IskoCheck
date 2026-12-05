using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using IskoCheck.Web.Middleware;

[Collection("Integration")]
public class DeviceIdMiddlewareTests(DatabaseFixture db)
{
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

    [Fact]
    public async Task FirstRequest_WithoutCookie_IssuesIcDidWithTheDocumentedOptions()
    {
        var response = await NewClient().GetAsync("/Account/Login");

        var cookie = Assert.Single(DeviceCookies(response));
        Assert.True(Guid.TryParse(cookie.Value.Value, out _));
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal("/", cookie.Path.Value);

        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        var drift = (cookie.Expires!.Value - time.GetUtcNow().AddDays(365)).Duration();
        Assert.True(drift < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task RequestWithIcDid_ReusesItAndIssuesNoSecondCookie()
    {
        var response = await NewClient().SendAsync(RequestWithDevice("/Account/Login", "existing-device"));

        response.EnsureSuccessStatusCode();
        Assert.Empty(DeviceCookies(response));
    }

    [Fact]
    public async Task StaticFile_GetsNoDeviceCookie()
    {
        var response = await NewClient().GetAsync("/css/site.css");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(DeviceCookies(response));
    }

    [Fact]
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

        var row = Assert.Single(events);
        var clock = scope.ServiceProvider.GetRequiredService<ClockService>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        Assert.Equal(UsageEventType.BoardViewed, row.Type);
        Assert.Equal(64, row.DeviceHash.Length);
        Assert.NotEqual(deviceId, row.DeviceHash);
        Assert.Equal(clock.Today(), row.ServiceDate);
        Assert.Equal(time.GetUtcNow().UtcDateTime, row.CreatedAtUtc);
    }

    [Fact]
    public async Task BoardCards_WritesNoUsageEvent()
    {
        var deviceId = Guid.NewGuid().ToString();
        var expectedHash = DeviceHasher.Compute(deviceId, TestSalt);

        var response = await NewClient().SendAsync(RequestWithDevice("/Board/Cards", deviceId));
        response.EnsureSuccessStatusCode();

        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await ctx.UsageEvents.AnyAsync(e => e.DeviceHash == expectedHash));
    }
}