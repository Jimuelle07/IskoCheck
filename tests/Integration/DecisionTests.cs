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

[Collection("Integration")]
public partial class DecisionTests(DatabaseFixture db)
{
    [Fact]
    public async Task Decision_DetailsPage_RendersExactlyThreeChoices()
    {
        var windowId = await CreateWindowAsync();

        var html = await (await NewClient().GetAsync($"/Window/{windowId}")).Content.ReadAsStringAsync();

        var form = html[html.IndexOf($"/Window/{windowId}/Decision", StringComparison.Ordinal)..];
        form = form[..form.IndexOf("</form>", StringComparison.Ordinal)];
        var values = DecisionValueRegex().Matches(form).Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "Went", "DidNotGo", "WentLater" }, values);
    }

    [Fact]
    public async Task Decision_ValidValue_SavesOneUsageEventWithoutBroadcast()
    {
        var hub = new RecordingHubContext();
        await using var factory = db.Factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<IHubContext<StatusHub>>(hub)));
        var windowId = await CreateWindowAsync();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, deviceId) = await OpenDetailsAsync(client, windowId);

        var response = await PostDecisionAsync(client, windowId, token, "DidNotGo");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#decide", response.Headers.Location!.OriginalString);
        Assert.Empty(hub.Calls);

        var row = Assert.Single(await DecisionsForAsync(windowId));
        Assert.Equal(UsageEventType.DecisionReported, row.Type);
        Assert.Equal("DidNotGo", row.Value);
        Assert.Equal(windowId, row.ServiceWindowId);
        Assert.Equal(64, row.DeviceHash.Length);
        Assert.Equal(DeviceHasher.Compute(deviceId, "test-salt"), row.DeviceHash);
        Assert.Equal(factory.Services.GetRequiredService<ClockService>().Today(), row.ServiceDate);
        Assert.Equal(factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime, row.CreatedAtUtc);

        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains("Thanks, noted.", page);
    }

    [Fact]
    public async Task Decision_RepeatedSubmissions_EachSaveARow()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        foreach (var value in new[] { "Went", "Went", "WentLater" })
        {
            Assert.Equal(HttpStatusCode.Redirect, (await PostDecisionAsync(client, windowId, token, value)).StatusCode);
        }

        var rows = await DecisionsForAsync(windowId);
        Assert.Equal(new[] { "Went", "Went", "WentLater" }, rows.Select(r => r.Value).Order().ToArray());
    }

    [Fact]
    public async Task Decision_Chosen_IsMarkedOnReturn()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostDecisionAsync(client, windowId, token, "WentLater");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}#decide", response.Headers.Location!.OriginalString);
        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        var selected = ButtonWithValue(page, "WentLater");
        Assert.Contains("aria-pressed=\"true\"", selected);
        Assert.Contains("is-selected", selected);
        foreach (var value in new[] { "Went", "DidNotGo" })
        {
            var button = ButtonWithValue(page, value);
            Assert.Contains("aria-pressed=\"false\"", button);
            Assert.DoesNotContain("is-selected", button);
        }

        static string ButtonWithValue(string html, string value)
        {
            var valueIndex = html.IndexOf($"name=\"Value\" value=\"{value}\"", StringComparison.Ordinal);
            Assert.True(valueIndex >= 0, $"Expected a decision button for {value}.");
            var buttonStart = html.LastIndexOf("<button", valueIndex, StringComparison.Ordinal);
            Assert.True(buttonStart >= 0, $"Expected a decision button for {value}.");
            return html[buttonStart..(html.IndexOf('>', valueIndex) + 1)];
        }
    }

    [Theory]
    [InlineData("went")]
    [InlineData("Maybe")]
    [InlineData("Went today, it was fine")]
    [InlineData("")]
    public async Task Decision_InvalidValue_ReturnsBadRequestAndSavesNothing(string value)
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var (token, _) = await OpenDetailsAsync(client, windowId);

        var response = await PostDecisionAsync(client, windowId, token, value);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await DecisionsForAsync(windowId));
    }

    [Fact]
    public async Task Decision_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        await OpenDetailsAsync(client, windowId);

        var response = await client.PostAsync($"/Window/{windowId}/Decision",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Value"] = "Went" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await DecisionsForAsync(windowId));
    }

    [Fact]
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

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Empty(await DecisionsForAsync(windowId));
    }

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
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
