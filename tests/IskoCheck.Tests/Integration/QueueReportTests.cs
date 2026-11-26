using System.Net;
using System.Text.RegularExpressions;
using IskoCheck.Web.Controllers;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

[Collection("Integration")]
public partial class QueueReportTests(DatabaseFixture db)
{
    [Fact]
    public async Task QueueReport_Submitted_ShowsOnWindowWithAge()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, deviceId) = await OpenDetailsAsync(client, windowId);

        var response = await PostReportAsync(client, windowId, token, "Long");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}", response.Headers.Location!.OriginalString);

        var row = Assert.Single(await ReportsForAsync(windowId));
        Assert.Equal(QueueLevel.Long, row.Level);
        Assert.Equal(db.Factory.Services.GetRequiredService<ClockService>().Today(), row.ServiceDate);
        Assert.Equal(64, row.DeviceHash.Length);
        Assert.Equal(DeviceHasher.Compute(deviceId, "test-salt"), row.DeviceHash);

        var html = await (await client.GetAsync($"/Window/{windowId}")).Content.ReadAsStringAsync();
        var studentBlock = html[html.IndexOf("student-reports-heading", StringComparison.Ordinal)..];
        Assert.Contains("Student-reported", studentBlock);
        Assert.Contains("Long", studentBlock);
        Assert.Contains("just now", studentBlock);
        Assert.Contains("1 reports today", studentBlock);

        // FR-010: the official block is untouched by a student report.
        var officialBlock = OfficialBlock(html);
        Assert.Contains("No official post yet", officialBlock);
        Assert.DoesNotContain("Long", officialBlock);
    }

    [Fact]
    public async Task QueueReport_SecondWithin15Min_Rejected()
    {
        var clock = (FakeTimeProvider)db.Factory.Services.GetRequiredService<TimeProvider>();
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        Assert.Equal(HttpStatusCode.Redirect, (await PostReportAsync(client, windowId, token, "Short")).StatusCode);

        clock.Advance(TimeSpan.FromMinutes(14));
        var second = await PostReportAsync(client, windowId, token, "Long");
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Single(await ReportsForAsync(windowId));

        var page = await (await client.GetAsync(second.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains(WindowController.DuplicateReportMessage, page);

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Redirect, (await PostReportAsync(client, windowId, token, "Moderate")).StatusCode);
        Assert.Equal(2, (await ReportsForAsync(windowId)).Count);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("Bogus")]
    [InlineData("")]
    public async Task QueueReport_InvalidLevel_ReturnsBadRequestAndSavesNothing(string level)
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostReportAsync(client, windowId, token, level);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ReportsForAsync(windowId));
    }

    [Fact]
    public async Task QueueReport_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        await OpenDetailsAsync(client, windowId);

        var response = await client.PostAsync($"/Window/{windowId}/QueueReport",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["QueueLevel"] = "Long" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ReportsForAsync(windowId));
    }

    [Fact]
    public async Task QueueReport_OverPublicPostLimit_Returns429AndSavesNothing()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        // 30 rejected posts use up this device's public-post permits without writing a row.
        for (var i = 0; i < 30; i++)
        {
            await PostReportAsync(client, windowId, token, "Bogus");
        }

        var response = await PostReportAsync(client, windowId, token, "Long");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Empty(await ReportsForAsync(windowId));
    }

    [Fact]
    public async Task QueueReport_Saved_BroadcastsWindowUpdatedOnlyAfterSave()
    {
        var hub = new RecordingHubContext();
        await using var factory = db.Factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<IHubContext<StatusHub>>(hub)));
        var windowId = await CreateWindowAsync();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await OpenDetailsAsync(client, windowId);

        Assert.Equal(HttpStatusCode.Redirect, (await PostReportAsync(client, windowId, token, "Long")).StatusCode);

        var call = Assert.Single(hub.Calls);
        Assert.Equal(StatusHub.WindowUpdated, call.Method);
        Assert.Equal(new object?[] { windowId }, call.Args);

        // A rejected duplicate and an invalid level save nothing, so they must not broadcast.
        await PostReportAsync(client, windowId, token, "Short");
        await PostReportAsync(client, windowId, token, "Bogus");
        Assert.Single(hub.Calls);
    }

    [Fact]
    public async Task QueueReport_UnknownWindow_ReturnsNotFound()
    {
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, await CreateWindowAsync());

        var response = await PostReportAsync(client, int.MaxValue, token, "Long");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    // GETs the details page: it issues the ic_did cookie and renders the antiforgery token.
    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        var token = TokenRegex().Match(html);
        Assert.True(token.Success, "No antiforgery token on the details page");

        var deviceId = response.Headers.GetValues("Set-Cookie")
            .Single(v => v.StartsWith($"{DeviceIdMiddleware.CookieName}=", StringComparison.Ordinal))
            .Split(';', 2)[0].Split('=', 2)[1];

        return (WebUtility.HtmlDecode(token.Groups[1].Value), deviceId);
    }

    private static Task<HttpResponseMessage> PostReportAsync(HttpClient client, int windowId, string token, string level) =>
        client.PostAsync($"/Window/{windowId}/QueueReport", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["QueueLevel"] = level,
            ["__RequestVerificationToken"] = token
        }));

    private static string OfficialBlock(string html)
    {
        var start = html.IndexOf("official-status-heading", StringComparison.Ordinal);
        var end = html.IndexOf("student-reports-heading", start, StringComparison.Ordinal);
        return html[start..end];
    }

    private async Task<int> CreateWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var window = new ServiceWindow
        {
            Office = new Office
            {
                Name = $"Office {suffix}",
                Kind = OfficeKind.Registrar,
                Building = "Main",
                Latitude = 14.5m,
                Longitude = 121.0m,
                IsActive = true
            },
            Name = $"Window {suffix}",
            RoleLabel = "Registrar window rep",
            IsActive = true
        };
        ctx.ServiceWindows.Add(window);
        await ctx.SaveChangesAsync();
        return window.Id;
    }

    private async Task<List<QueueReport>> ReportsForAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .QueueReports.AsNoTracking().Where(r => r.ServiceWindowId == windowId).ToListAsync();
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    // Records Clients.All sends; the controller uses nothing else on the hub.
    private sealed class RecordingHubContext : IHubContext<StatusHub>, IHubClients, IClientProxy
    {
        public List<(string Method, object?[] Args)> Calls { get; } = new();

        IHubClients IHubContext<StatusHub>.Clients => this;
        IGroupManager IHubContext<StatusHub>.Groups => throw new NotSupportedException();
        public IClientProxy All => this;

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            lock (Calls) Calls.Add((method, args));
            return Task.CompletedTask;
        }

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Client(string connectionId) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
        public IClientProxy Group(string groupName) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy User(string userId) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }
}
