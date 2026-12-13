using System.Net;
using IskoCheck.Web.Controllers;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[Collection("Integration")]
public class ConfirmationTests(DatabaseFixture db)
{
    private const string AlreadyConfirmed = "You already confirmed this window today.";
    private const string Reliability60 = "60% matched \u00B7 5 confirmations, last 30 days";

    private async Task<int> CreateWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var office = new Office
        {
            Name = $"Office {suffix}",
            Kind = OfficeKind.Registrar,
            Building = "Main",
            Latitude = 14.5979m,
            Longitude = 121.0085m,
            IsActive = true
        };
        var window = new ServiceWindow
        {
            Office = office,
            Name = $"Window {suffix}",
            RoleLabel = "Registrar window rep",
            IsActive = true
        };
        ctx.ServiceWindows.Add(window);
        await ctx.SaveChangesAsync();
        return window.Id;
    }

    // GETs the details page. Call once per client: the device id is read from the
    // response that first issues the ic_did cookie.
    private static async Task<(string Html, string Token, string DeviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        return (html, AntiforgeryHelper.ExtractToken(html, $"/Window/{windowId}"), DeviceCookie.From(response));
    }

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient client, int windowId, string? token, string? matched)
    {
        var fields = new Dictionary<string, string>();
        if (token is not null) fields[AntiforgeryHelper.FieldName] = token;
        if (matched is not null) fields["Matched"] = matched;
        fields["cf-turnstile-response"] = "test-token";
        return client.PostAsync($"/Window/{windowId}/Confirmation", new FormUrlEncodedContent(fields));
    }

    private static async Task<string> PageAsync(HttpClient client, HttpResponseMessage redirect) =>
        await (await client.GetAsync(redirect.Headers.Location)).Content.ReadAsStringAsync();

    private async Task<List<Confirmation>> RowsAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Confirmations.AsNoTracking()
            .Where(c => c.ServiceWindowId == windowId)
            .OrderBy(c => c.Id)
            .ToListAsync();
    }

    // Prior-day confirmations from distinct devices, dated relative to today's service day.
    private async Task SeedConfirmationsAsync(int windowId, params (int DaysAgo, bool Matched)[] rows)
    {
        using var scope = db.Factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<ClockService>();
        var today = clock.Today();
        foreach (var (daysAgo, matched) in rows)
        {
            var date = today.AddDays(-daysAgo);
            ctx.Confirmations.Add(new Confirmation
            {
                ServiceWindowId = windowId,
                ServiceDate = date,
                Matched = matched,
                CreatedAtUtc = clock.ToUtc(date.ToDateTime(new TimeOnly(9, 0))),
                DeviceHash = DeviceHasher.Compute($"seed-{daysAgo}", "test-salt")
            });
        }
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Confirmation_Stored_AgainstWindowAndServiceDay()
    {
        var windowId = await CreateWindowAsync();
        await SeedConfirmationsAsync(windowId, (1, true), (2, true), (10, false), (29, false));
        var client = db.NewClient();

        var (html, token, deviceId) = await OpenDetailsAsync(client, windowId);
        Assert.Contains("Not enough confirmations yet", html);   // 4 is below the threshold

        var response = await PostAsync(client, windowId, token, "true");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#confirm", response.Headers.Location!.OriginalString);

        var rows = await RowsAsync(windowId);
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        var today = clock.Today();
        var row = Assert.Single(rows, r => r.ServiceDate == today);
        Assert.Equal(windowId, row.ServiceWindowId);
        Assert.True(row.Matched);
        Assert.Equal(DeviceHasher.Compute(deviceId, "test-salt"), row.DeviceHash);
        Assert.Equal(64, row.DeviceHash.Length);
        Assert.Equal(time.GetUtcNow().UtcDateTime, row.CreatedAtUtc);
        Assert.Equal(5, rows.Count);

        var page = await PageAsync(client, response);
        Assert.Contains("Thanks, your answer helps the next student.", page);
        Assert.Contains(Reliability60, page);   // 3 of 5 matched
        Assert.DoesNotContain("Not enough confirmations yet", page);
        Assert.DoesNotContain(AlreadyConfirmed, page);
    }

    [Fact]
    public async Task Confirmation_SecondSameDay_Rejected()
    {
        var windowId = await CreateWindowAsync();
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var first = db.NewClient();
        var (_, token, _) = await OpenDetailsAsync(first, windowId);

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(first, windowId, token, "true")).StatusCode);

        // Same device, same service day: rejected, the first answer stands.
        var second = await PostAsync(first, windowId, token, "false");
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.True(Assert.Single(await RowsAsync(windowId)).Matched);
        Assert.Contains(AlreadyConfirmed, await PageAsync(first, second));

        // Another device, same service day: accepted.
        var other = db.NewClient();
        var (_, otherToken, _) = await OpenDetailsAsync(other, windowId);
        var otherResponse = await PostAsync(other, windowId, otherToken, "true");
        Assert.Equal(HttpStatusCode.Redirect, otherResponse.StatusCode);
        Assert.DoesNotContain(AlreadyConfirmed, await PageAsync(other, otherResponse));
        var rows = await RowsAsync(windowId);
        Assert.Equal(2, rows.Count);
        Assert.NotEqual(rows[0].DeviceHash, rows[1].DeviceHash);

        // Same device, next service day: accepted.
        var today = clock.Today();
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var nextDay = await PostAsync(first, windowId, token, "false");
        Assert.Equal(HttpStatusCode.Redirect, nextDay.StatusCode);
        Assert.DoesNotContain(AlreadyConfirmed, await PageAsync(first, nextDay));
        rows = await RowsAsync(windowId);
        Assert.Equal(3, rows.Count);
        Assert.Equal(rows[0].DeviceHash, rows[2].DeviceHash);
        Assert.Equal(today.AddDays(1), rows[2].ServiceDate);
        Assert.False(rows[2].Matched);
    }

    [Fact]
    public async Task Confirmation_MatchedAndDidNotMatch_AreStoredFaithfully()
    {
        var windowId = await CreateWindowAsync();
        var first = db.NewClient();
        var second = db.NewClient();

        await PostAsync(first, windowId, (await OpenDetailsAsync(first, windowId)).Token, "true");
        await PostAsync(second, windowId, (await OpenDetailsAsync(second, windowId)).Token, "false");

        var rows = await RowsAsync(windowId);
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].Matched);
        Assert.False(rows[1].Matched);
    }

    [Fact]
    public async Task Confirmation_Answered_ShowsChoiceAndDisablesButtons()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (_, token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, "false");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#confirm", response.Headers.Location!.OriginalString);
        var page = WebUtility.HtmlDecode(await PageAsync(client, response));
        var start = page.IndexOf("id=\"confirm\"", StringComparison.Ordinal);
        var end = page.IndexOf("id=\"decide\"", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "Expected confirmation and decision sections in order.");
        var section = page[start..end];
        Assert.Contains("You answered today. You can answer again tomorrow.", section);
        Assert.Contains("<fieldset disabled", section);
        Assert.Contains("aria-pressed=\"true\"", ButtonWithLabel(section, "Went today: didn’t match"));
        Assert.Contains("aria-pressed=\"false\"", ButtonWithLabel(section, "Went today: matched"));

        var other = db.NewClient();
        var (otherPage, _, _) = await OpenDetailsAsync(other, windowId);
        Assert.DoesNotContain("You answered today", otherPage);
        Assert.DoesNotContain("<fieldset disabled", otherPage);

        static string ButtonWithLabel(string html, string label)
        {
            var labelIndex = html.IndexOf($"aria-label=\"{label}\"", StringComparison.Ordinal);
            Assert.True(labelIndex >= 0, $"Expected a button labelled {label}.");
            var buttonStart = html.LastIndexOf("<button", labelIndex, StringComparison.Ordinal);
            Assert.True(buttonStart >= 0, $"Expected a button labelled {label}.");
            return html[buttonStart..(html.IndexOf('>', labelIndex) + 1)];
        }
    }

    [Fact]
    public async Task Confirmation_MissingChoice_SavesNothing()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (_, token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, null);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#confirm", response.Headers.Location!.OriginalString);
        Assert.Contains("Choose whether the status matched what you saw.", await PageAsync(client, response));
        Assert.Empty(await RowsAsync(windowId));
    }

    [Fact]
    public async Task Confirmation_FailedHumanCheck_SavesNothing()
    {
        var windowId = await CreateWindowAsync();
        using var factory = db.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(db.Clock);
            services.AddHttpClient("turnstile")
                .ConfigurePrimaryHttpMessageHandler(() => new FailedTurnstileHandler());
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var (_, token, _) = await OpenDetailsAsync(client, windowId);

        using var response = await PostAsync(client, windowId, token, "true");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#confirm", response.Headers.Location!.OriginalString);
        Assert.Contains(WindowController.ConfirmHumanCheckFailedMessage, await PageAsync(client, response));
        Assert.Empty(await RowsAsync(windowId));
    }

    private sealed class FailedTurnstileHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":false}""", System.Text.Encoding.UTF8, "application/json")
            });
    }

    [Fact]
    public async Task Confirmation_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, null, "true");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await RowsAsync(windowId));
    }
}
