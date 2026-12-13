using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class QueueReportTests(DatabaseFixture db)
{
    private const string DuplicateMessage = "You already reported this window in the last 15 minutes.";

    [Fact]
    public async Task QueueReport_Submitted_ShowsOnWindowWithAge()
    {
        // Suspensions are global rows: a fresh service day keeps another test's active
        // suspension out of the official block.
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (token, deviceId) = await OpenDetailsAsync(client, windowId);

        var response = await PostReportAsync(client, windowId, token, "Long");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#report", response.Headers.Location!.OriginalString);

        var row = Assert.Single(await ReportsForAsync(windowId));
        Assert.Equal(QueueLevel.Long, row.Level);
        Assert.Equal(db.Factory.Services.GetRequiredService<ClockService>().Today(), row.ServiceDate);
        Assert.Equal(64, row.DeviceHash.Length);
        Assert.Equal(DeviceHasher.Compute(deviceId, "test-salt"), row.DeviceHash);

        var html = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains("Thanks, your report is in.", ReportSection(html));
        var studentBlock = html[html.IndexOf("student-reports-heading", StringComparison.Ordinal)..];
        Assert.Contains("Student-reported", studentBlock);
        Assert.Contains(">Long</p>", studentBlock);                         // the report line, not the radio label
        Assert.Contains("just now \u00B7 1 report today", studentBlock);

        // FR-010: the official block is untouched by a student report.
        var officialBlock = OfficialBlock(html);
        Assert.Contains("No official post yet", officialBlock);
        Assert.DoesNotContain("Long", officialBlock);

        var nextPage = await (await client.GetAsync($"/Window/{windowId}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Thanks, your report is in.", nextPage);
    }

    [Fact]
    public async Task QueueReport_SecondWithin15Min_Rejected()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        Assert.Equal(HttpStatusCode.Redirect, (await PostReportAsync(client, windowId, token, "Short")).StatusCode);

        db.Advance(TimeSpan.FromMinutes(14));   // 09:14
        var second = await PostReportAsync(client, windowId, token, "Long");
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#report", second.Headers.Location!.OriginalString);
        Assert.Equal(QueueLevel.Short, Assert.Single(await ReportsForAsync(windowId)).Level);
        var page = await (await client.GetAsync(second.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains(DuplicateMessage, page);
        Assert.Contains(DuplicateMessage, ReportSection(page));

        db.Advance(TimeSpan.FromMinutes(2));    // 09:16
        var third = await PostReportAsync(client, windowId, token, "Moderate");
        Assert.Equal(HttpStatusCode.Redirect, third.StatusCode);
        page = await (await client.GetAsync(third.Headers.Location)).Content.ReadAsStringAsync();
        Assert.DoesNotContain(DuplicateMessage, page);

        var rows = await ReportsForAsync(windowId);
        Assert.Equal(2, rows.Count);
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        Assert.Equal(new TimeOnly(9, 0), TimeOnly.FromDateTime(clock.ToManila(rows[0].CreatedAtUtc)));
        Assert.Equal(new TimeOnly(9, 16), TimeOnly.FromDateTime(clock.ToManila(rows[1].CreatedAtUtc)));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("Bogus")]
    public async Task QueueReport_InvalidLevel_ReturnsBadRequestAndSavesNothing(string level)
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostReportAsync(client, windowId, token, level);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ReportsForAsync(windowId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task QueueReport_NoLevelChosen_ShowsHintAndSavesNothing(string? level)
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);
        var fields = new Dictionary<string, string> { [AntiforgeryHelper.FieldName] = token };
        if (level is not null) fields["QueueLevel"] = level;

        var response = await client.PostAsync($"/Window/{windowId}/QueueReport", new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#report", response.Headers.Location!.OriginalString);
        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains("Choose how long the queue is, then submit.", ReportSection(page));
        Assert.Empty(await ReportsForAsync(windowId));
    }

    [Fact]
    public async Task QueueReport_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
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
        var client = db.NewClient();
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

        using var observer = factory.CreateClient();
        var reportBefore = await observer.GetStringAsync($"/Window/{windowId}/StudentReport");
        Assert.Contains("No recent student reports", reportBefore);
        Assert.DoesNotContain("Long", reportBefore);

        Assert.Equal(HttpStatusCode.Redirect, (await PostReportAsync(client, windowId, token, "Long")).StatusCode);

        var call = Assert.Single(hub.Calls);
        Assert.Equal(StatusHub.WindowUpdated, call.Method);
        Assert.Equal(new object?[] { windowId }, call.Args);

        var reportAfter = await observer.GetStringAsync($"/Window/{windowId}/StudentReport");
        Assert.Contains("Long", reportAfter);
        Assert.DoesNotContain("No recent student reports", reportAfter);

        // A rejected duplicate and an invalid level save nothing, so they must not broadcast.
        await PostReportAsync(client, windowId, token, "Short");
        await PostReportAsync(client, windowId, token, "Bogus");
        Assert.Single(hub.Calls);
    }

    [Fact]
    public async Task QueueReport_UnknownWindow_ReturnsNotFound()
    {
        var client = db.NewClient();
        var (token, _) = await OpenDetailsAsync(client, await CreateWindowAsync());

        var response = await PostReportAsync(client, int.MaxValue, token, "Long");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var fragment = await client.GetAsync($"/Window/{int.MaxValue}/StudentReport");
        Assert.Equal(HttpStatusCode.NotFound, fragment.StatusCode);
    }

    // GETs the details page: it issues the ic_did cookie and renders the antiforgery token.
    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        return (AntiforgeryHelper.ExtractToken(html, $"/Window/{windowId}"), DeviceCookie.From(response));
    }

    private static Task<HttpResponseMessage> PostReportAsync(HttpClient client, int windowId, string token, string level) =>
        client.PostAsync($"/Window/{windowId}/QueueReport", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["QueueLevel"] = level,
            [AntiforgeryHelper.FieldName] = token
        }));

    private static string ReportSection(string html)
    {
        var start = html.IndexOf("id=\"report\"", StringComparison.Ordinal);
        var end = html.IndexOf("id=\"confirm\"", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "Expected report and confirmation sections in order.");
        return html[start..end];
    }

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
                Latitude = 14.5979m,
                Longitude = 121.0085m,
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
            .QueueReports.AsNoTracking().Where(r => r.ServiceWindowId == windowId)
            .OrderBy(r => r.Id).ToListAsync();
    }
}
