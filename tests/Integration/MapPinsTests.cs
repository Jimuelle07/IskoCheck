using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class MapPinsTests(DatabaseFixture db)
{
    private const string RoleLabel = "Registrar window rep";

    [Fact]
    public async Task MapPins_OnePinPerActiveOffice()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var (repId, repEmail) = await CreateRepAsync();

        var single1 = await AddOfficeAsync($"Single A {suffix}", 14.598123m, 121.010456m);
        var single2 = await AddOfficeAsync($"Single B {suffix}", 14.597000m, 121.011000m);
        var twoWindows = await AddOfficeAsync($"Two windows {suffix}", 14.596500m, 121.009500m);
        var inactive = await AddOfficeAsync($"Inactive {suffix}", 14.5979m, 121.0085m, isActive: false);

        await AddWindowAsync(single1, "Window 1");
        await AddWindowAsync(single2, "Window 1");
        var first = await AddWindowAsync(twoWindows, "Window 1");
        var second = await AddWindowAsync(twoWindows, "Window 2");
        var hidden = await AddWindowAsync(twoWindows, $"Inactive window {suffix}", isActive: false);
        await AddWindowAsync(inactive, "Window in inactive office");
        await AddPostAsync(first, WindowState.Open, Now().AddMinutes(-10), repId, note: "Only 20 numbers left", cutoff: true);

        var (status, json) = await GetPinsAsync();
        Assert.Equal(HttpStatusCode.OK, status);
        using var doc = JsonDocument.Parse(json);
        var pins = doc.RootElement.EnumerateArray().ToList();

        foreach (var (id, lat, lng) in new[]
                 {
                     (single1, 14.598123m, 121.010456m),
                     (single2, 14.597000m, 121.011000m),
                     (twoWindows, 14.596500m, 121.009500m)
                 })
        {
            var pin = Assert.Single(pins, p => p.GetProperty("officeId").GetInt32() == id);
            Assert.Equal(JsonValueKind.Number, pin.GetProperty("lat").ValueKind);
            Assert.Equal(JsonValueKind.Number, pin.GetProperty("lng").ValueKind);
            Assert.Equal(lat, pin.GetProperty("lat").GetDecimal());
            Assert.Equal(lng, pin.GetProperty("lng").GetDecimal());
            foreach (var name in new[] { "name", "worstState", "windows", "suspension" })
                Assert.True(pin.TryGetProperty(name, out _), $"Pin is missing '{name}'");
        }
        Assert.DoesNotContain(pins, p => p.GetProperty("officeId").GetInt32() == inactive);

        var two = pins.Single(p => p.GetProperty("officeId").GetInt32() == twoWindows);
        var windows = two.GetProperty("windows").EnumerateArray().ToList();
        Assert.Equal([first, second], windows.Select(w => w.GetProperty("id").GetInt32()));
        Assert.DoesNotContain(hidden, windows.Select(w => w.GetProperty("id").GetInt32()));

        var open = windows[0];
        Assert.Equal("Window 1", open.GetProperty("name").GetString());
        Assert.Equal("Open", open.GetProperty("displayState").GetString());
        Assert.Equal("Open", open.GetProperty("label").GetString());
        Assert.Equal($"Official office · {RoleLabel}", open.GetProperty("source").GetString());
        Assert.Equal("10 min ago", open.GetProperty("age").GetString());
        Assert.True(open.GetProperty("cutoff").GetBoolean());
        Assert.Equal("Only 20 numbers left", open.GetProperty("note").GetString());
        Assert.Equal("No recent student reports", open.GetProperty("studentReport").GetString());

        // FR-013: no user identity in the public payload.
        Assert.DoesNotContain(repId, json);
        Assert.DoesNotContain(repEmail, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("postedByUserId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MapPins_PinState_FollowsPrecedence()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var (repId, _) = await CreateRepAsync();
        var now = Now();

        var openClosed = await AddOfficeAsync($"Open+Closed {suffix}");
        await AddPostAsync(await AddWindowAsync(openClosed, "A"), WindowState.Closed, now.AddMinutes(-5), repId);
        await AddPostAsync(await AddWindowAsync(openClosed, "B"), WindowState.Open, now.AddMinutes(-5), repId);

        var unconfirmedLimited = await AddOfficeAsync($"Unconfirmed+Limited {suffix}");
        await AddWindowAsync(unconfirmedLimited, "No post");
        await AddPostAsync(await AddWindowAsync(unconfirmedLimited, "B"), WindowState.Limited, now.AddMinutes(-5), repId);

        var closedUnconfirmed = await AddOfficeAsync($"Closed+Unconfirmed {suffix}");
        await AddWindowAsync(closedUnconfirmed, "No post");
        await AddPostAsync(await AddWindowAsync(closedUnconfirmed, "B"), WindowState.Closed, now.AddMinutes(-5), repId);

        // 5 h is past the default 240-minute threshold, so both Open posts are stale.
        var allStale = await AddOfficeAsync($"All stale {suffix}");
        await AddPostAsync(await AddWindowAsync(allStale, "A"), WindowState.Open, now.AddHours(-5), repId);
        await AddPostAsync(await AddWindowAsync(allStale, "B"), WindowState.Open, now.AddHours(-5), repId);

        var noWindows = await AddOfficeAsync($"No windows {suffix}");

        var pins = await PinsByOfficeAsync();
        Assert.Equal("Open", pins[openClosed].GetProperty("worstState").GetString());
        Assert.Equal("Limited", pins[unconfirmedLimited].GetProperty("worstState").GetString());
        Assert.Equal("Closed", pins[closedUnconfirmed].GetProperty("worstState").GetString());
        Assert.Equal("Unconfirmed", pins[allStale].GetProperty("worstState").GetString());
        Assert.All(pins[allStale].GetProperty("windows").EnumerateArray(),
            w => Assert.Equal("Unconfirmed today", w.GetProperty("label").GetString()));
        Assert.Equal("Unconfirmed", pins[noWindows].GetProperty("worstState").GetString());
        Assert.Equal(JsonValueKind.Null, pins[openClosed].GetProperty("suspension").ValueKind);

        var suspensionId = await AddSuspensionAsync($"Classes suspended {suffix}", now);
        try
        {
            pins = await PinsByOfficeAsync();
            foreach (var id in new[] { openClosed, unconfirmedLimited, closedUnconfirmed, allStale, noWindows })
            {
                Assert.Equal("Suspended", pins[id].GetProperty("worstState").GetString());
                Assert.Equal($"Classes suspended {suffix}", pins[id].GetProperty("suspension").GetProperty("title").GetString());
                Assert.All(pins[id].GetProperty("windows").EnumerateArray(), w =>
                {
                    Assert.Equal("Suspended", w.GetProperty("displayState").GetString());
                    Assert.Equal("Official suspension", w.GetProperty("source").GetString());
                });
            }
        }
        finally
        {
            // An active suspension overrides every pin and card, so it must not outlive this test.
            await DeleteSuspensionAsync(suspensionId);
        }
    }

    [Fact]
    public async Task MapPins_ActiveSuspension_NoOpenOrLimitedPin()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var (repId, _) = await CreateRepAsync();
        var now = Now();

        var first = await AddOfficeAsync($"Suspended A {suffix}");
        await AddPostAsync(await AddWindowAsync(first, "Window 1"), WindowState.Open, now.AddMinutes(-5), repId);
        var second = await AddOfficeAsync($"Suspended B {suffix}");
        await AddPostAsync(await AddWindowAsync(second, "Window 1"), WindowState.Open, now.AddMinutes(-5), repId);

        var pins = await PinsByOfficeAsync();
        Assert.Equal("Open", pins[first].GetProperty("worstState").GetString());
        Assert.Equal("Open", pins[second].GetProperty("worstState").GetString());

        var title = $"Classes suspended {suffix}";
        var suspensionId = await AddSuspensionAsync(title, now);
        try
        {

            pins = await PinsByOfficeAsync();

            Assert.All(pins.Values, pin =>
            {
                Assert.Equal("Suspended", pin.GetProperty("worstState").GetString());
                Assert.Equal(JsonValueKind.Object, pin.GetProperty("suspension").ValueKind);
                Assert.All(pin.GetProperty("windows").EnumerateArray(), w =>
                    Assert.DoesNotContain(w.GetProperty("displayState").GetString(),
                        new[] { "Open", "Limited" }));
            });

            foreach (var id in new[] { first, second })
                Assert.Equal(title, pins[id].GetProperty("suspension").GetProperty("title").GetString());
        }
        finally
        {
            await DeleteSuspensionAsync(suspensionId);
        }
    }

    [Fact]
    public async Task MapPins_WindowEntriesCarryFullStatus()
    {

        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var suffix = Guid.NewGuid().ToString("N");
        var (repId, _) = await CreateRepAsync();

        var officeId = await AddOfficeAsync($"Full status {suffix}");
        var windowId = await AddWindowAsync(officeId, "Window 1");
        await AddPostAsync(windowId, WindowState.Open, Now().AddMinutes(-10), repId,
            note: "Bring your ID", cutoff: true);

        var client = db.NewClient();
        var html = await client.GetStringAsync($"/Window/{windowId}");
        var token = AntiforgeryHelper.ExtractToken(html, $"/Window/{windowId}");
        var report = await client.PostAsync($"/Window/{windowId}/QueueReport",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["QueueLevel"] = "Long",
                [AntiforgeryHelper.FieldName] = token,
                ["cf-turnstile-response"] = "test-token"
            }));
        Assert.Equal(HttpStatusCode.Redirect, report.StatusCode);
        db.Advance(TimeSpan.FromMinutes(3));

        var pins = await PinsByOfficeAsync();

        var entry = Assert.Single(pins[officeId].GetProperty("windows").EnumerateArray());
        Assert.Equal(windowId, entry.GetProperty("id").GetInt32());
        Assert.Equal("Open", entry.GetProperty("displayState").GetString());
        Assert.Equal("Open", entry.GetProperty("label").GetString());
        Assert.Equal($"Official office \u00B7 {RoleLabel}", entry.GetProperty("source").GetString());
        Assert.Equal("13 min ago", entry.GetProperty("age").GetString());
        Assert.True(entry.GetProperty("cutoff").GetBoolean());
        Assert.Equal("Bring your ID", entry.GetProperty("note").GetString());
        Assert.StartsWith("Long \u00B7 3 min ago \u00B7 1 report today",
            entry.GetProperty("studentReport").GetString());
    }
    private async Task<(HttpStatusCode, string)> GetPinsAsync()
    {
        // A fresh client with no cookies: the endpoint is anonymous.
        var client = db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync("/Map/Pins");
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<Dictionary<int, JsonElement>> PinsByOfficeAsync()
    {
        var (status, json) = await GetPinsAsync();
        Assert.Equal(HttpStatusCode.OK, status);
        return JsonDocument.Parse(json).RootElement.EnumerateArray()
            .ToDictionary(p => p.GetProperty("officeId").GetInt32());
    }

    private DateTime Now() => db.Clock.GetUtcNow().UtcDateTime;

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<int> AddOfficeAsync(string name, decimal lat = 14.5979m, decimal lng = 121.0108m, bool isActive = true) =>
        WithDbAsync(async ctx =>
        {
            var office = new Office
            {
                Name = name, Kind = OfficeKind.Registrar, Building = "Main",
                Latitude = lat, Longitude = lng, IsActive = isActive
            };
            ctx.Offices.Add(office);
            await ctx.SaveChangesAsync();
            return office.Id;
        });

    private Task<int> AddWindowAsync(int officeId, string name, bool isActive = true) =>
        WithDbAsync(async ctx =>
        {
            var window = new ServiceWindow { OfficeId = officeId, Name = name, RoleLabel = RoleLabel, IsActive = isActive };
            ctx.ServiceWindows.Add(window);
            await ctx.SaveChangesAsync();
            return window.Id;
        });

    private Task<int> AddPostAsync(
        int windowId, WindowState state, DateTime postedAtUtc, string repId, string? note = null, bool cutoff = false) =>
        WithDbAsync(async ctx =>
        {
            var post = new OfficeStatus
            {
                ServiceWindowId = windowId,
                State = state,
                Note = note,
                CutoffReached = cutoff,
                PostedAtUtc = postedAtUtc,
                ServiceDate = db.Factory.Services.GetRequiredService<ClockService>().Today(),
                PostedByUserId = repId,
                RoleLabelSnapshot = RoleLabel
            };
            ctx.OfficeStatuses.Add(post);
            await ctx.SaveChangesAsync();
            return post.Id;
        });

    private async Task<(string Id, string Email)> CreateRepAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"map-rep-{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
        Assert.True((await users.CreateAsync(user, "Test-Pass1!")).Succeeded);
        return (user.Id, email);
    }

    private Task<int> AddSuspensionAsync(string title, DateTime now) =>
        WithDbAsync(async ctx =>
        {
            var suspension = new Suspension
            {
                SourceKind = SuspensionSource.Pup,
                SourceUrl = "https://example.test/advisory",
                Title = title,
                Type = SuspensionType.Classes,
                StartsAtUtc = now.AddHours(-1),
                EndsAtUtc = now.AddHours(1),
                PublishedAtUtc = now.AddMinutes(-5),
                IngestedAtUtc = now,
                ExternalId = Guid.NewGuid().ToString("N")
            };
            ctx.Suspensions.Add(suspension);
            await ctx.SaveChangesAsync();
            return suspension.Id;
        });

    private Task DeleteSuspensionAsync(int id) =>
        WithDbAsync(ctx => ctx.Suspensions.Where(s => s.Id == id).ExecuteDeleteAsync());
}
