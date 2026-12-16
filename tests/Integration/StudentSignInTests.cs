using System.Net;
using System.Text;
using System.Text.Json;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public class StudentSignInTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    private const string SignInMessage = "You already reported today. Sign in with Google to report again.";
    private const string DuplicateMessage = "You reported this window in the last 5 minutes.";

    [Test]
    public async Task SignedIn_SecondReportSameDay_Accepted()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var firstWindowId = await CreateWindowAsync();
        var secondWindowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = NewClient(factory);
        var (anonymousToken, _) = await OpenDetailsAsync(client, firstWindowId);

        Assert.That((await PostReportAsync(client, firstWindowId, anonymousToken, "Short")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        await SignInAsync(client, $"/Window/{secondWindowId}");
        var (signedInToken, _) = await OpenDetailsAsync(client, secondWindowId);

        var response = await PostReportAsync(client, secondWindowId, signedInToken, "Long");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(await ReportsForAsync(firstWindowId), Has.Exactly(1).Items);
        var secondReports = await ReportsForAsync(secondWindowId);
        Assert.That(secondReports, Has.Exactly(1).Items);
        Assert.That(secondReports.Single().Level, Is.EqualTo(QueueLevel.Long));
        Assert.That(await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync(), Does.Not.Contain(SignInMessage));
    }

    [Test]
    public async Task SignedIn_SameWindowWithin5Min_Rejected()
    {
        db.AdvanceToNextServiceDay(new TimeOnly(9, 0));
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = NewClient(factory);
        await OpenDetailsAsync(client, windowId);
        await SignInAsync(client, $"/Window/{windowId}");
        var (token, _) = await OpenDetailsAsync(client, windowId);

        Assert.That((await PostReportAsync(client, windowId, token, "Short")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        db.Advance(TimeSpan.FromMinutes(4));

        var response = await PostReportAsync(client, windowId, token, "Long");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var reports = await ReportsForAsync(windowId);
        Assert.That(reports, Has.Exactly(1).Items);
        Assert.That(reports.Single().Level, Is.EqualTo(QueueLevel.Short));
        var page = await (await client.GetAsync(response.Headers.Location)).Content.ReadAsStringAsync();
        Assert.That(page, Does.Contain(DuplicateMessage));
    }

    [Test]
    public async Task SignedIn_StoresOnlyHashedSubject()
    {
        var windowId = await CreateWindowAsync();
        using var factory = CreateFactory();
        using var client = NewClient(factory);
        await SignInAsync(client, $"/Window/{windowId}");
        var (token, _) = await OpenDetailsAsync(client, windowId);

        Assert.That((await PostReportAsync(client, windowId, token, "Moderate")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var reports = await ReportsForAsync(windowId);
        Assert.That(reports, Has.Exactly(1).Items);
        var row = reports.Single();
        Assert.That(row.StudentHash!, Does.Match("^[0-9a-fA-F]{64}$"));
        Assert.That(row.StudentHash, Is.Not.EqualTo("test-sub-1"));
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entityType = context.Model.FindEntityType(typeof(QueueReport))!;
        var stringProperties = entityType.GetProperties().Where(property => property.ClrType == typeof(string)).ToList();
        var rows = await context.QueueReports.Cast<object>().ToListAsync();
        Assert.That(rows.Any(entity => stringProperties.Any(property =>
            string.Equals(property.GetGetter().GetClrValue(entity) as string, "test-sub-1", StringComparison.Ordinal))), Is.False);
    }

    [Test]
    public async Task StudentPage_WhenSignedIn_OffersContinueAndSignOutInsteadOfGoogle()
    {
        using var factory = CreateFactory();
        using var client = NewClient(factory);
        await SignInAsync(client, "/Map");

        var html = await client.GetStringAsync("/Student?returnUrl=%2FMap");

        Assert.That(html, Does.Contain("You're signed in"));
        Assert.That(html, Does.Contain("href=\"/Map\">Continue</a>"));
        Assert.That(html, Does.Contain("action=\"/Student/SignOut\""));
        Assert.That(html, Does.Contain("Student account"));
        Assert.That(html, Does.Not.Contain("Sign in with Google"));
        Assert.That(html, Does.Not.Contain("Create an account with Google"));
    }

    [Test]
    public async Task SignIn_RejectsExternalReturnUrl()
    {
        using var factory = CreateFactory();
        using var client = NewClient(factory);

        var response = await client.GetAsync("/Student/SignIn?returnUrl=https%3A%2F%2Fevil.example");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var authorization = response.Headers.Location!;
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(authorization.Query);
        var stateValues = query["state"];
        Assert.That(stateValues, Has.Exactly(1).Items);
        Assert.That(stateValues[0], Is.TypeOf<string>());
        var state = stateValues[0]!;
        var callback = await client.GetAsync($"/signin-google?code=x&state={Uri.EscapeDataString(state)}");

        Assert.That(callback.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(callback.Headers.Location!.OriginalString, Is.EqualTo("/"));
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        db.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Google:ClientId"] = "test-client-id",
                ["Google:ClientSecret"] = "test-client-secret"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(db.Clock);
                services.PostConfigure<GoogleOptions>("Google", options =>
                {
                    options.ClientId = "test-client-id";
                    options.ClientSecret = "test-client-secret";
                    options.Backchannel = new HttpClient(new GoogleBackchannelHandler());
                });
                services.AddHttpClient("turnstile")
                    .ConfigurePrimaryHttpMessageHandler(() => new TurnstileHandler());
            });
        });

    private static HttpClient NewClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    private static async Task SignInAsync(HttpClient client, string returnUrl)
    {
        var challenge = await client.GetAsync($"/Student/SignIn?returnUrl={Uri.EscapeDataString(returnUrl)}");
        Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var authorization = challenge.Headers.Location!;
        Assert.That(authorization.Host, Is.EqualTo("accounts.google.com"));
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(authorization.Query);
        var stateValues = query["state"];
        Assert.That(stateValues, Has.Exactly(1).Items);
        Assert.That(stateValues[0], Is.TypeOf<string>());
        var state = stateValues[0]!;
        var cookies = string.Join(";", challenge.Headers.GetValues("Set-Cookie"));
        Assert.That(cookies, Does.Contain(".AspNetCore.Correlation."));

        var callback = await client.GetAsync($"/signin-google?code=x&state={Uri.EscapeDataString(state)}");

        Assert.That(callback.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(callback.Headers.Location!.OriginalString, Is.EqualTo(returnUrl));
        Assert.That((callback.Headers.GetValues("Set-Cookie")).Any(cookie => cookie.StartsWith("ic_student=", StringComparison.Ordinal)), Is.True);
    }

    private static async Task<(string token, string deviceId)> OpenDetailsAsync(HttpClient client, int windowId)
    {
        var response = await client.GetAsync($"/Window/{windowId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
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

    private async Task<int> CreateWindowAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N");
        var window = new ServiceWindow
        {
            Office = new Office
            {
                Name = $"Student sign-in office {suffix}",
                Kind = OfficeKind.Registrar,
                Building = "Main",
                Latitude = 14.5979m,
                Longitude = 121.0085m,
                IsActive = true
            },
            Name = $"Student sign-in window {suffix}",
            RoleLabel = "Registrar window rep",
            IsActive = true
        };
        context.ServiceWindows.Add(window);
        await context.SaveChangesAsync();
        return window.Id;
    }

    private async Task<List<QueueReport>> ReportsForAsync(int windowId)
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .QueueReports.AsNoTracking().Where(report => report.ServiceWindowId == windowId)
            .OrderBy(report => report.Id).ToListAsync();
    }

    private sealed class TurnstileHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"success\":true}", Encoding.UTF8, "application/json")
            });
    }

    private sealed class GoogleBackchannelHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal)
                ? "{\"access_token\":\"test-access-token\",\"token_type\":\"Bearer\",\"expires_in\":3600}"
                : "{\"sub\":\"test-sub-1\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json")
            });
        }
    }
}
