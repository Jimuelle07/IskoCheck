using System.Net;
using System.Text.RegularExpressions;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public partial class DecisionTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Decision_DetailsPage_RendersExactlyThreeChoices()
    {
        var windowId = await CreateWindowAsync();

        var html = await (await NewClient().GetAsync($"/Window/{windowId}")).Content.ReadAsStringAsync();

        var form = html[html.IndexOf($"/Window/{windowId}/Decision", StringComparison.Ordinal)..];
        form = form[..form.IndexOf("</form>", StringComparison.Ordinal)];
        var values = DecisionValueRegex().Matches(form).Select(m => m.Groups[1].Value).ToArray();
        Assert.That(values, Is.EqualTo(new[] { "Went", "DidNotGo", "WentLater" }));
    }

    [Test]
    public async Task Decision_ValidValue_SavesOneUsageEventWithoutBroadcast()
    {
        var hub = new RecordingHubContext();
        await using var factory = db.Factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<IHubContext<StatusHub>>(hub)));
        var windowId = await CreateWindowAsync();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, deviceId) = await OpenDetailsAsync(client, windowId);

        var response = await PostDecisionAsync(client, windowId, token, "DidNotGo");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith($"/Window/{windowId}#decide"));
        Assert.That(hub.Calls, Is.Empty);

        var decisions = await DecisionsForAsync(windowId);
        Assert.That(decisions, Has.Exactly(1).Items);
        var row = decisions.Single();
        Assert.That(row.Type, Is.EqualTo(UsageEventType.DecisionReported));
        Assert.That(row.Value, Is.EqualTo("DidNotGo"));
        Assert.That(row.ServiceWindowId, Is.EqualTo(windowId));
        Assert.That(row.DeviceHash.Length, Is.EqualTo(64));
        Assert.That(row.DeviceHash, Is.EqualTo(DeviceHasher.Compute(deviceId, "test-salt")));
        Assert.That(row.ServiceDate, Is.EqualTo(factory.Services.GetRequiredService<ClockService>().Today()));
        Assert.That(row.CreatedAtUtc, Is.EqualTo(factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime));

        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.That(page, Does.Contain("Thanks, noted."));
    }

    [Test]
    public async Task Decision_RepeatedSubmissions_EachSaveARow()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        foreach (var value in new[] { "Went", "Went", "WentLater" })
        {
            Assert.That((await PostDecisionAsync(client, windowId, token, value)).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        }

        var rows = await DecisionsForAsync(windowId);
        Assert.That(rows.Select(r => r.Value).Order().ToArray(), Is.EqualTo(new[] { "Went", "Went", "WentLater" }));
    }

    [Test]
    public async Task Decision_Chosen_IsMarkedOnReturn()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostDecisionAsync(client, windowId, token, "WentLater");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location!.OriginalString, Does.EndWith($"/Window/{windowId}#decide"));
        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        var selected = ButtonWithValue(page, "WentLater");
        Assert.That(selected, Does.Contain("aria-pressed=\"true\""));
        Assert.That(selected, Does.Contain("is-selected"));
        foreach (var value in new[] { "Went", "DidNotGo" })
        {
            var button = ButtonWithValue(page, value);
            Assert.That(button, Does.Contain("aria-pressed=\"false\""));
            Assert.That(button, Does.Not.Contain("is-selected"));
        }

        static string ButtonWithValue(string html, string value)
        {
            var valueIndex = html.IndexOf($"name=\"Value\" value=\"{value}\"", StringComparison.Ordinal);
            Assert.That(valueIndex >= 0, Is.True, $"Expected a decision button for {value}.");
            var buttonStart = html.LastIndexOf("<button", valueIndex, StringComparison.Ordinal);
            Assert.That(buttonStart >= 0, Is.True, $"Expected a decision button for {value}.");
            return html[buttonStart..(html.IndexOf('>', valueIndex) + 1)];
        }
    }

    [TestCase("went")]
    [TestCase("Maybe")]
    [TestCase("Went today, it was fine")]
    [TestCase("")]
    public async Task Decision_InvalidValue_ReturnsBadRequestAndSavesNothing(string value)
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostDecisionAsync(client, windowId, token, value);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await DecisionsForAsync(windowId), Is.Empty);
    }

    [Test]
    public async Task Decision_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        await OpenDetailsAsync(client, windowId);

        var response = await client.PostAsync($"/Window/{windowId}/Decision",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Value"] = "Went" }));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await DecisionsForAsync(windowId), Is.Empty);
    }

    [Test]
    public async Task Decision_OverPublicPostLimit_Returns429AndSavesNothing()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        for (var i = 0; i < 30; i++)
        {
            await PostDecisionAsync(client, windowId, token, "Maybe");
        }

        var response = await PostDecisionAsync(client, windowId, token, "Went");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(await DecisionsForAsync(windowId), Is.Empty);
    }

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();
        return (AntiforgeryHelper.ExtractToken(html, $"/Window/{windowId}"), DeviceCookie.From(response));
    }

    private static Task<HttpResponseMessage> PostDecisionAsync(HttpClient client, int windowId, string token, string value) =>
        client.PostAsync($"/Window/{windowId}/Decision", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Value"] = value,
            [AntiforgeryHelper.FieldName] = token
        }));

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

    private async Task<List<UsageEvent>> DecisionsForAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().UsageEvents.AsNoTracking()
            .Where(e => e.ServiceWindowId == windowId && e.Type == UsageEventType.DecisionReported)
            .ToListAsync();
    }

    [GeneratedRegex("name=\"Value\" value=\"([^\"]+)\"")]
    private static partial Regex DecisionValueRegex();
}
