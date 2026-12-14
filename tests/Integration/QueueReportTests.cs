using System.Net;
using IskoCheck.Web.Controllers;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[Collection("Integration")]
public class QueueReportTests(DatabaseFixture db)
{
    private const string SignInMessage = "You already reported today. Sign in with Google to report again.";

    [Fact]
    public async Task QueueReport_Submitted_ShowsOnWindowWithAge()
    {
        // Suspensions are global rows: a fresh service day keeps another test's active
        // suspension out of the official block.
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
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
        Assert.Contains("<span class=\"student-level\">Long</span>", studentBlock);
        Assert.Contains("<span class=\"student-line\">1 report today</span>", studentBlock);
        Assert.Contains("<span class=\"student-line\">just now</span>", studentBlock);

        // FR-010: the official block is untouched by a student report.
        var officialBlock = OfficialBlock(html);
        Assert.Contains("No official post yet", officialBlock);
        Assert.DoesNotContain("Long", officialBlock);

        var nextPage = await (await client.GetAsync($"/Window/{windowId}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Thanks, your report is in.", nextPage);
    }

    [Fact]
    public async Task QueueReport_SecondReportSameDay_RequiresSignIn()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var firstWindowId = await CreateWindowAsync();
        var secondWindowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (firstToken, _) = await OpenDetailsAsync(client, firstWindowId);

        Assert.Equal(HttpStatusCode.Redirect,
            (await PostReportAsync(client, firstWindowId, firstToken, "Short")).StatusCode);
        var (secondToken, _) = await OpenDetailsAsync(client, secondWindowId);

        var second = await PostReportAsync(client, secondWindowId, secondToken, "Long");

        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.EndsWith($"/Window/{secondWindowId}#report", second.Headers.Location!.OriginalString);
        Assert.Single(await ReportsForAsync(firstWindowId));
        Assert.Empty(await ReportsForAsync(secondWindowId));
        var page = await (await client.GetAsync(second.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains(SignInMessage, page);
        Assert.Contains(SignInMessage, ReportSection(page));
    }

    [Fact]
    public async Task QueueReport_FailedHumanCheck_SavesNothing()
    {
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory(humanCheckSucceeds: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostReportAsync(client, windowId, token, "Long");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Empty(await ReportsForAsync(windowId));
        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains("Your report was not sent. Reload the page and try again.", page);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("Bogus")]
    public async Task QueueReport_InvalidLevel_ReturnsBadRequestAndSavesNothing(string level)
    {
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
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
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await OpenDetailsAsync(client, windowId);
        var fields = new Dictionary<string, string>
        {
            [AntiforgeryHelper.FieldName] = token,
            ["cf-turnstile-response"] = "test-token"
        };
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
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await OpenDetailsAsync(client, windowId);

        var response = await client.PostAsync($"/Window/{windowId}/QueueReport",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["QueueLevel"] = "Long",
                ["cf-turnstile-response"] = "test-token"
            }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ReportsForAsync(windowId));
    }

    [Fact]
    public async Task QueueReport_OverPublicPostLimit_Returns429AndSavesNothing()
    {
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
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
        await using var factory = CreateFactory(configureServices: services => services.AddSingleton<IHubContext<StatusHub>>(hub));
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
    public async Task QueueReport_DuringOfficialSuspension_IsRefusedAndFormHidden()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await OpenDetailsAsync(client, windowId);
        var nowUtc = db.Clock.GetUtcNow().UtcDateTime;
        var suspensionId = await CreateSuspensionAsync(nowUtc);

        try
        {
            var response = await PostReportAsync(client, windowId, token, "Long");

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Empty(await ReportsForAsync(windowId));
            var report = ReportSection(await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync());
            Assert.Contains(WindowController.SuspendedReportMessage, report);
            Assert.Contains("Reports are paused.", report);
            Assert.DoesNotContain($"/Window/{windowId}/QueueReport", report);
        }
        finally
        {
            await DeleteSuspensionAsync(suspensionId);
        }

        var reopened = ReportSection(await (await client.GetAsync($"/Window/{windowId}")).Content.ReadAsStringAsync());
        Assert.Contains($"/Window/{windowId}/QueueReport", reopened);
        Assert.DoesNotContain("Reports are paused.", reopened);
    }

    [Fact]
    public async Task QueueReport_UnknownWindow_ReturnsNotFound()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await OpenDetailsAsync(client, await CreateWindowAsync());

        var response = await PostReportAsync(client, int.MaxValue, token, "Long");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var fragment = await client.GetAsync($"/Window/{int.MaxValue}/StudentReport");
        Assert.Equal(HttpStatusCode.NotFound, fragment.StatusCode);
    }

    // GETs the details page: it issues the ic_did cookie and renders the antiforgery token.
    private WebApplicationFactory<Program> CreateFactory(bool humanCheckSucceeds = true, Action<IServiceCollection>? configureServices = null) =>
        db.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(db.Clock);
            services.PostConfigure<GoogleOptions>("Google", options =>
            {
                options.ClientId = "test-client-id";
                options.ClientSecret = "test-client-secret";
            });
            configureServices?.Invoke(services);
            services.AddHttpClient("turnstile")
                .ConfigurePrimaryHttpMessageHandler(() => new TurnstileHandler(humanCheckSucceeds));
        }));

    private sealed class TurnstileHandler(bool success) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = success ? """{"success":true}""" : """{"success":false}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var deviceId = response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(cookie => cookie.StartsWith($"{IskoCheck.Web.Middleware.DeviceIdMiddleware.CookieName}=", StringComparison.Ordinal))
                ? DeviceCookie.From(response)
                : string.Empty;
        return (AntiforgeryHelper.ExtractToken(html, $"/Window/{windowId}"), deviceId);
    }

    private static Task<HttpResponseMessage> PostReportAsync(HttpClient client, int windowId, string token, string level) =>
        client.PostAsync($"/Window/{windowId}/QueueReport", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["QueueLevel"] = level,
            [AntiforgeryHelper.FieldName] = token,
            ["cf-turnstile-response"] = "test-token"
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

    private async Task<int> CreateSuspensionAsync(DateTime nowUtc)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suspension = new Suspension
        {
            SourceKind = SuspensionSource.Pup,
            Type = SuspensionType.ClassesAndWork,
            Title = $"Test suspension {Guid.NewGuid():N}",
            SourceUrl = "https://www.pup.edu.ph/test-suspension",
            ExternalId = $"{Guid.NewGuid():N}{Guid.NewGuid():N}",
            StartsAtUtc = nowUtc.AddHours(-1),
            EndsAtUtc = nowUtc.AddHours(4),
            PublishedAtUtc = nowUtc.AddMinutes(-10),
            IngestedAtUtc = nowUtc,
            Origin = SuspensionOrigin.ManualEntry
        };
        ctx.Suspensions.Add(suspension);
        await ctx.SaveChangesAsync();
        return suspension.Id;
    }

    private async Task DeleteSuspensionAsync(int id)
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Suspensions.Where(s => s.Id == id).ExecuteDeleteAsync();
    }

    private async Task<List<QueueReport>> ReportsForAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .QueueReports.AsNoTracking().Where(r => r.ServiceWindowId == windowId)
            .OrderBy(r => r.Id).ToListAsync();
    }
}
