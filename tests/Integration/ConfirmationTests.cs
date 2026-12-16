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

public class ConfirmationTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string AlreadyConfirmed = "You already confirmed this window today.";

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
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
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

    [Test]
    public async Task Confirmation_Stored_AgainstWindowAndServiceDay()
    {
        var windowId = await CreateWindowAsync();
        await SeedConfirmationsAsync(windowId, (1, true), (2, true), (10, false), (29, false));
        var client = db.NewClient();

        var (_, token, deviceId) = await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, "true");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith($"/Window/{windowId}#confirm"));

        var rows = await RowsAsync(windowId);
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        var today = clock.Today();
        Assert.That(rows.Where(r => r.ServiceDate == today), Has.Exactly(1).Items);
        var row = rows.Single(r => r.ServiceDate == today);
        Assert.That(row.ServiceWindowId, Is.EqualTo(windowId));
        Assert.That(row.Matched, Is.True);
        Assert.That(row.DeviceHash, Is.EqualTo(DeviceHasher.Compute(deviceId, "test-salt")));
        Assert.That(row.DeviceHash.Length, Is.EqualTo(64));
        Assert.That(row.CreatedAtUtc, Is.EqualTo(time.GetUtcNow().UtcDateTime));
        Assert.That(rows.Count, Is.EqualTo(5));

        var page = await PageAsync(client, response);
        Assert.That(page, Does.Contain("Thanks, your answer helps the next student."));
        Assert.That(page, Does.Not.Contain(AlreadyConfirmed));
    }

    [Test]
    public async Task Confirmation_SecondSameDay_Rejected()
    {
        var windowId = await CreateWindowAsync();
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var first = db.NewClient();
        var (_, token, _) = await OpenDetailsAsync(first, windowId);

        Assert.That((await PostAsync(first, windowId, token, "true")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        // Same device, same service day: rejected, the first answer stands.
        var second = await PostAsync(first, windowId, token, "false");
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var confirmations = await RowsAsync(windowId);
        Assert.That(confirmations, Has.Exactly(1).Items);
        Assert.That(confirmations.Single().Matched, Is.True);
        Assert.That(await PageAsync(first, second), Does.Contain(AlreadyConfirmed));

        // Another device, same service day: accepted.
        var other = db.NewClient();
        var (_, otherToken, _) = await OpenDetailsAsync(other, windowId);
        var otherResponse = await PostAsync(other, windowId, otherToken, "true");
        Assert.That(otherResponse.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(await PageAsync(other, otherResponse), Does.Not.Contain(AlreadyConfirmed));
        var rows = await RowsAsync(windowId);
        Assert.That(rows.Count, Is.EqualTo(2));
        Assert.That(rows[1].DeviceHash, Is.Not.EqualTo(rows[0].DeviceHash));

        // Same device, next service day: accepted.
        var today = clock.Today();
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var nextDay = await PostAsync(first, windowId, token, "false");
        Assert.That(nextDay.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(await PageAsync(first, nextDay), Does.Not.Contain(AlreadyConfirmed));
        rows = await RowsAsync(windowId);
        Assert.That(rows.Count, Is.EqualTo(3));
        Assert.That(rows[2].DeviceHash, Is.EqualTo(rows[0].DeviceHash));
        Assert.That(rows[2].ServiceDate, Is.EqualTo(today.AddDays(1)));
        Assert.That(rows[2].Matched, Is.False);
    }

    [Test]
    public async Task Confirmation_MatchedAndDidNotMatch_AreStoredFaithfully()
    {
        var windowId = await CreateWindowAsync();
        var first = db.NewClient();
        var second = db.NewClient();

        await PostAsync(first, windowId, (await OpenDetailsAsync(first, windowId)).Token, "true");
        await PostAsync(second, windowId, (await OpenDetailsAsync(second, windowId)).Token, "false");

        var rows = await RowsAsync(windowId);
        Assert.That(rows.Count, Is.EqualTo(2));
        Assert.That(rows[0].Matched, Is.True);
        Assert.That(rows[1].Matched, Is.False);
    }

    [Test]
    public async Task Confirmation_Answered_ShowsChoiceAndDisablesButtons()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (_, token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, "false");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith($"/Window/{windowId}#confirm"));
        var page = WebUtility.HtmlDecode(await PageAsync(client, response));
        var start = page.IndexOf("id=\"confirm\"", StringComparison.Ordinal);
        var end = page.IndexOf("id=\"decide\"", StringComparison.Ordinal);
        Assert.That(start >= 0 && end > start, Is.True, "Expected confirmation and decision sections in order.");
        var section = page[start..end];
        Assert.That(section, Does.Contain("You answered today. You can answer again tomorrow."));
        Assert.That(section, Does.Contain("<fieldset class=\"visit-fieldset\" disabled"));
        Assert.That(ButtonWithLabel(section, "Went today: didn’t match"), Does.Contain("aria-pressed=\"true\""));
        Assert.That(ButtonWithLabel(section, "Went today: matched"), Does.Contain("aria-pressed=\"false\""));

        var other = db.NewClient();
        var (otherPage, _, _) = await OpenDetailsAsync(other, windowId);
        Assert.That(otherPage, Does.Not.Contain("You answered today"));
        Assert.That(otherPage, Does.Not.Contain("<fieldset class=\"visit-fieldset\" disabled"));

        static string ButtonWithLabel(string html, string label)
        {
            var labelIndex = html.IndexOf($"aria-label=\"{label}\"", StringComparison.Ordinal);
            Assert.That(labelIndex >= 0, Is.True, $"Expected a button labelled {label}.");
            var buttonStart = html.LastIndexOf("<button", labelIndex, StringComparison.Ordinal);
            Assert.That(buttonStart >= 0, Is.True, $"Expected a button labelled {label}.");
            return html[buttonStart..(html.IndexOf('>', labelIndex) + 1)];
        }
    }

    [Test]
    public async Task Confirmation_MissingChoice_SavesNothing()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        var (_, token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith($"/Window/{windowId}#confirm"));
        Assert.That(await PageAsync(client, response), Does.Contain("Choose whether the status matched what you saw."));
        Assert.That(await RowsAsync(windowId), Is.Empty);
    }

    [Test]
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

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith($"/Window/{windowId}#confirm"));
        Assert.That(await PageAsync(client, response), Does.Contain(WindowController.ConfirmHumanCheckFailedMessage));
        Assert.That(await RowsAsync(windowId), Is.Empty);
    }

    private sealed class FailedTurnstileHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":false}""", System.Text.Encoding.UTF8, "application/json")
            });
    }

    [Test]
    public async Task Confirmation_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = db.NewClient();
        await OpenDetailsAsync(client, windowId);

        var response = await PostAsync(client, windowId, null, "true");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await RowsAsync(windowId), Is.Empty);
    }
}
