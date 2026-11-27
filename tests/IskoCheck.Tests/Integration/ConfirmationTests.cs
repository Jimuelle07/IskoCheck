using System.Net;
using System.Text.RegularExpressions;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public partial class ConfirmationTests(DatabaseFixture db)
{
    private const string AlreadyConfirmed = "You already confirmed this window today.";

    private HttpClient NewClient()
    {
        var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{DeviceIdMiddleware.CookieName}={Guid.NewGuid()}");
        return client;
    }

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
            Latitude = 14.5m,
            Longitude = 121.0m,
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

    private static async Task<string> TokenAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var token = TokenRegex().Match(html);
        Assert.True(token.Success, "No antiforgery token on the details page");
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient client, int windowId, string? token, string? matched)
    {
        var fields = new Dictionary<string, string>();
        if (token is not null) fields["__RequestVerificationToken"] = token;
        if (matched is not null) fields["matched"] = matched;
        return client.PostAsync($"/Window/{windowId}/Confirmation", new FormUrlEncodedContent(fields));
    }

    private async Task<List<Confirmation>> RowsAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Confirmations.AsNoTracking()
            .Where(c => c.ServiceWindowId == windowId)
            .OrderBy(c => c.Id)
            .ToListAsync();
    }

    [Fact]
    public async Task Confirmation_Stored_AgainstWindowAndServiceDay()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var token = await TokenAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, "true");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/Window/{windowId}", response.Headers.Location!.OriginalString);

        var row = Assert.Single(await RowsAsync(windowId));
        var clock = db.Factory.Services.GetRequiredService<ClockService>();
        var time = db.Factory.Services.GetRequiredService<TimeProvider>();
        Assert.Equal(windowId, row.ServiceWindowId);
        Assert.Equal(clock.Today(), row.ServiceDate);
        Assert.True(row.Matched);
        Assert.Matches("^[0-9a-f]{64}$", row.DeviceHash);
        Assert.Equal(time.GetUtcNow().UtcDateTime, row.CreatedAtUtc);

        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.DoesNotContain(AlreadyConfirmed, page);
    }

    [Fact]
    public async Task Confirmation_SecondSameDay_Rejected()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var token = await TokenAsync(client, windowId);

        var first = await PostAsync(client, windowId, token, "true");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

        var second = await PostAsync(client, windowId, token, "false");
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);

        var row = Assert.Single(await RowsAsync(windowId));
        Assert.True(row.Matched);

        var page = await (await client.GetAsync(second.Headers.Location)).Content.ReadAsStringAsync();
        Assert.Contains(AlreadyConfirmed, page);
    }

    [Fact]
    public async Task Confirmation_DifferentDevice_CanConfirmSameWindowSameDay()
    {
        var windowId = await CreateWindowAsync();
        var first = NewClient();
        var second = NewClient();

        await PostAsync(first, windowId, await TokenAsync(first, windowId), "true");
        await PostAsync(second, windowId, await TokenAsync(second, windowId), "true");

        var rows = await RowsAsync(windowId);
        Assert.Equal(2, rows.Count);
        Assert.NotEqual(rows[0].DeviceHash, rows[1].DeviceHash);
    }

    [Fact]
    public async Task Confirmation_SameDevice_CanConfirmAgainOnTheNextServiceDay()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var token = await TokenAsync(client, windowId);
        await PostAsync(client, windowId, token, "true");

        using (var scope = db.Factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await ctx.Confirmations.SingleAsync(c => c.ServiceWindowId == windowId);
            row.ServiceDate = row.ServiceDate.AddDays(-1);
            await ctx.SaveChangesAsync();
        }

        var again = await PostAsync(client, windowId, token, "false");
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);

        var rows = await RowsAsync(windowId);
        Assert.Equal(2, rows.Count);
        Assert.Equal(rows[0].DeviceHash, rows[1].DeviceHash);
        Assert.NotEqual(rows[0].ServiceDate, rows[1].ServiceDate);
    }

    [Fact]
    public async Task Confirmation_MatchedAndDidNotMatch_AreStoredFaithfully()
    {
        var windowId = await CreateWindowAsync();
        var first = NewClient();
        var second = NewClient();

        await PostAsync(first, windowId, await TokenAsync(first, windowId), "true");
        await PostAsync(second, windowId, await TokenAsync(second, windowId), "false");

        var rows = await RowsAsync(windowId);
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].Matched);
        Assert.False(rows[1].Matched);
    }

    [Fact]
    public async Task Confirmation_MissingChoice_SavesNothing()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        var token = await TokenAsync(client, windowId);

        var response = await PostAsync(client, windowId, token, null);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Empty(await RowsAsync(windowId));
    }

    [Fact]
    public async Task Confirmation_WithoutAntiforgeryToken_IsRejected()
    {
        var windowId = await CreateWindowAsync();
        var client = NewClient();
        await TokenAsync(client, windowId);

        var response = await PostAsync(client, windowId, null, "true");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await RowsAsync(windowId));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();
}