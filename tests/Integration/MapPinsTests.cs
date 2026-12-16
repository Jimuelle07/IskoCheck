using System.Net;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class MapPinsTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string RoleLabel = "Registrar window rep";

    [Test]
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
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        using var doc = JsonDocument.Parse(json);
        var pins = doc.RootElement.EnumerateArray().ToList();

        foreach (var (id, lat, lng) in new[]
                 {
                     (single1, 14.598123m, 121.010456m),
                     (single2, 14.597000m, 121.011000m),
                     (twoWindows, 14.596500m, 121.009500m)
                 })
        {
            Assert.That(pins.Where(p => p.GetProperty("officeId").GetInt32() == id), Has.Exactly(1).Items);
            var pin = pins.Single(p => p.GetProperty("officeId").GetInt32() == id);
            Assert.That(pin.GetProperty("lat").ValueKind, Is.EqualTo(JsonValueKind.Number));
            Assert.That(pin.GetProperty("lng").ValueKind, Is.EqualTo(JsonValueKind.Number));
            Assert.That(pin.GetProperty("lat").GetDecimal(), Is.EqualTo(lat));
            Assert.That(pin.GetProperty("lng").GetDecimal(), Is.EqualTo(lng));
            foreach (var name in new[] { "name", "worstState", "windows", "suspension" })
                Assert.That(pin.TryGetProperty(name, out _), Is.True, $"Pin is missing '{name}'");
        }
        Assert.That(pins.Any(p => p.GetProperty("officeId").GetInt32() == inactive), Is.False);

        var two = pins.Single(p => p.GetProperty("officeId").GetInt32() == twoWindows);
        var windows = two.GetProperty("windows").EnumerateArray().ToList();
        Assert.That(windows.Select(w => w.GetProperty("id").GetInt32()), Is.EqualTo([first, second]));
        Assert.That(windows.Select(w => w.GetProperty("id").GetInt32()), Does.Not.Contain(hidden));

        var open = windows[0];
        Assert.That(open.GetProperty("name").GetString(), Is.EqualTo("Window 1"));
        Assert.That(open.GetProperty("displayState").GetString(), Is.EqualTo("Open"));
        Assert.That(open.GetProperty("label").GetString(), Is.EqualTo("Open"));
        Assert.That(open.GetProperty("source").GetString(), Is.EqualTo($"Official office · {RoleLabel}"));
        Assert.That(open.GetProperty("age").GetString(), Is.EqualTo("10 min ago"));
        Assert.That(open.GetProperty("cutoff").GetBoolean(), Is.True);
        Assert.That(open.GetProperty("note").GetString(), Is.EqualTo("Only 20 numbers left"));
        Assert.That(open.GetProperty("studentReport").GetString(), Is.EqualTo("No recent student reports"));

        // FR-013: no user identity in the public payload.
        Assert.That(json, Does.Not.Contain(repId));
        Assert.That(json, Does.Not.Contain(repEmail).IgnoreCase);
        Assert.That(json, Does.Not.Contain("postedByUserId").IgnoreCase);
        Assert.That(json, Does.Not.Contain("email").IgnoreCase);
    }

    [Test]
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
        Assert.That(pins[openClosed].GetProperty("worstState").GetString(), Is.EqualTo("Open"));
        Assert.That(pins[unconfirmedLimited].GetProperty("worstState").GetString(), Is.EqualTo("Limited"));
        Assert.That(pins[closedUnconfirmed].GetProperty("worstState").GetString(), Is.EqualTo("Closed"));
        Assert.That(pins[allStale].GetProperty("worstState").GetString(), Is.EqualTo("Unconfirmed"));
        foreach (var w in pins[allStale].GetProperty("windows").EnumerateArray())
            Assert.That(w.GetProperty("label").GetString(), Is.EqualTo("Unconfirmed today"));
        Assert.That(pins[noWindows].GetProperty("worstState").GetString(), Is.EqualTo("Unconfirmed"));
        Assert.That(pins[openClosed].GetProperty("suspension").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var suspensionId = await AddSuspensionAsync($"Classes suspended {suffix}", now);
        try
        {
            pins = await PinsByOfficeAsync();
            foreach (var id in new[] { openClosed, unconfirmedLimited, closedUnconfirmed, allStale, noWindows })
            {
                Assert.That(pins[id].GetProperty("worstState").GetString(), Is.EqualTo("Suspended"));
                Assert.That(pins[id].GetProperty("suspension").GetProperty("title").GetString(), Is.EqualTo($"Classes suspended {suffix}"));
                foreach (var w in pins[id].GetProperty("windows").EnumerateArray())
                {
                    Assert.That(w.GetProperty("displayState").GetString(), Is.EqualTo("Suspended"));
                    Assert.That(w.GetProperty("source").GetString(), Is.EqualTo("Official suspension"));
                }
            }
        }
        finally
        {
            // An active suspension overrides every pin and card, so it must not outlive this test.
            await DeleteSuspensionAsync(suspensionId);
        }
    }

    [Test]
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
        Assert.That(pins[first].GetProperty("worstState").GetString(), Is.EqualTo("Open"));
        Assert.That(pins[second].GetProperty("worstState").GetString(), Is.EqualTo("Open"));

        var title = $"Classes suspended {suffix}";
        var suspensionId = await AddSuspensionAsync(title, now);
        try
        {

            pins = await PinsByOfficeAsync();

            foreach (var pin in pins.Values)
            {
                Assert.That(pin.GetProperty("worstState").GetString(), Is.EqualTo("Suspended"));
                Assert.That(pin.GetProperty("suspension").ValueKind, Is.EqualTo(JsonValueKind.Object));
                foreach (var w in pin.GetProperty("windows").EnumerateArray())
                    Assert.That(new[] { "Open", "Limited" }, Does.Not.Contain(w.GetProperty("displayState").GetString()));
            }

            foreach (var id in new[] { first, second })
                Assert.That(pins[id].GetProperty("suspension").GetProperty("title").GetString(), Is.EqualTo(title));
        }
        finally
        {
            await DeleteSuspensionAsync(suspensionId);
        }
    }

    [Test]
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
        Assert.That(report.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        db.Advance(TimeSpan.FromMinutes(3));

        var pins = await PinsByOfficeAsync();

        var entries = pins[officeId].GetProperty("windows").EnumerateArray().ToList();
        Assert.That(entries, Has.Exactly(1).Items);
        var entry = entries[0];
        Assert.That(entry.GetProperty("id").GetInt32(), Is.EqualTo(windowId));
        Assert.That(entry.GetProperty("displayState").GetString(), Is.EqualTo("Open"));
        Assert.That(entry.GetProperty("label").GetString(), Is.EqualTo("Open"));
        Assert.That(entry.GetProperty("source").GetString(), Is.EqualTo($"Official office \u00B7 {RoleLabel}"));
        Assert.That(entry.GetProperty("age").GetString(), Is.EqualTo("13 min ago"));
        Assert.That(entry.GetProperty("cutoff").GetBoolean(), Is.True);
        Assert.That(entry.GetProperty("note").GetString(), Is.EqualTo("Bring your ID"));
        Assert.That(entry.GetProperty("studentReport").GetString(), Does.StartWith("Long \u00B7 3 min ago \u00B7 1 report today"));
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
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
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
        Assert.That((await users.CreateAsync(user, "Test-Pass1!")).Succeeded, Is.True);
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
