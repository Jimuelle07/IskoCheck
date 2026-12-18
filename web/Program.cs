using Microsoft.Extensions.Options;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using IskoCheck.Web.Data;
using IskoCheck.Web.Models;
using System.Threading.RateLimiting;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using IskoCheck.Web.Middleware;
using IskoCheck.Web.Services.Suspensions;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

var requiredReportAuthSettings = new[]
{
    "Google:ClientId",
    "Google:ClientSecret",
    "Turnstile:SiteKey",
    "Turnstile:SecretKey"
};
if (builder.Environment.IsProduction())
{
    var missing = requiredReportAuthSettings
        .Where(key => string.IsNullOrWhiteSpace(builder.Configuration[key]))
        .ToArray();
    if (missing.Length > 0)
    {
        throw new InvalidOperationException(
            $"Missing required production configuration key(s): {string.Join(", ", missing)}");
    }
}
else if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
{
    if (string.IsNullOrWhiteSpace(builder.Configuration["Turnstile:SiteKey"]))
        builder.Configuration["Turnstile:SiteKey"] = TurnstileOptions.TestSiteKey;
    if (string.IsNullOrWhiteSpace(builder.Configuration["Turnstile:SecretKey"]))
        builder.Configuration["Turnstile:SecretKey"] = TurnstileOptions.TestSecretKey;
}

// Render (behind the Vercel rewrite) terminates TLS in front of the single instance.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Add services to the container.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddControllersWithViews(options => options.ModelMetadataDetailsProviders.Add(new DefaultValidationMessages()))
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(options => options.DataAnnotationLocalizerProvider = (type, factory) =>
        new FallbackStringLocalizer(factory.Create(type), factory.Create(typeof(IskoCheck.Web.SharedResource))));
builder.Services.AddSignalR();
// Fragments render in the visitor's language: one cache entry per UI culture.
builder.Services.AddOutputCache(options => options.AddPolicy(BroadcastCoalescer.BoardPolicy,
    p => p.Expire(TimeSpan.FromSeconds(60)).Tag(BroadcastCoalescer.BoardTag)
        .VaryByValue(_ => new KeyValuePair<string, string>("culture", System.Globalization.CultureInfo.CurrentUICulture.Name))));
builder.Services.AddSingleton<BroadcastCoalescer>();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    // SVG joins the default HTML, CSS, JavaScript, and JSON compression types.
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[] { "image/svg+xml" });
});
builder.Services.AddWebEncoders(options =>
    options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement));

var connectionString =
    builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string"
        + "'DefaultConnection' not found.");

var databaseProvider = builder.Configuration["Database:Provider"];
if (databaseProvider is not null
    && !string.Equals(databaseProvider, "Postgres", StringComparison.OrdinalIgnoreCase)
    && !string.Equals(databaseProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException("Database:Provider must be 'Postgres' or 'SqlServer'.");
}

if (string.Equals(databaseProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddDbContext<AppDbContext, SqlServerAppDbContext>(options =>
        options.UseSqlServer(connectionString));
}
else
{
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseNpgsql(connectionString));
}
builder.Services.AddDataProtection()
    .PersistKeysToDbContext<AppDbContext>()
    .SetApplicationName("IskoCheck");
    
builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>();

var turnstileOptions = new TurnstileOptions
{
    SiteKey = builder.Configuration["Turnstile:SiteKey"] ?? string.Empty,
    SecretKey = builder.Configuration["Turnstile:SecretKey"] ?? string.Empty
};
builder.Services.Configure<TurnstileOptions>(options =>
{
    options.SiteKey = turnstileOptions.SiteKey;
    options.SecretKey = turnstileOptions.SecretKey;
});
builder.Services.AddSingleton(serviceProvider =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    return new StudentAuthOptions
    {
        GoogleEnabled = !string.IsNullOrWhiteSpace(configuration["Google:ClientId"])
            && !string.IsNullOrWhiteSpace(configuration["Google:ClientSecret"])
    };
});
builder.Services.AddHttpClient(TurnstileVerifier.HttpClientName);

builder.Services.AddAuthentication()
    .AddCookie("Student", options =>
    {
        options.Cookie.Name = "ic_student";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
    })
    .AddGoogle("Google", options =>
    {
        options.SignInScheme = "Student";
        options.CallbackPath = "/signin-google";
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Events.OnCreatingTicket = context =>
        {
            var subject = context.User.TryGetProperty("sub", out var sub)
                ? sub.GetString()
                : context.Principal?.FindFirst("sub")?.Value
                    ?? context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(subject))
                throw new InvalidOperationException("Google did not return an OpenID subject.");

            var hasher = context.HttpContext.RequestServices.GetRequiredService<DeviceHasher>();
            context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("student", hasher.HashStudent(subject))],
                "Student"));
            return Task.CompletedTask;
        };
    });
builder.Services.AddSingleton<IConfigureOptions<GoogleOptions>>(serviceProvider =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    return new ConfigureNamedOptions<GoogleOptions>("Google", options =>
    {
        // GoogleOptions validates these even when sign-in is disabled; the controller
        // prevents challenges until real credentials are configured.
        options.ClientId = configuration["Google:ClientId"] ?? "unconfigured";
        options.ClientSecret = configuration["Google:ClientSecret"] ?? "unconfigured";
    });
});

builder.Services.ConfigureApplicationCookie(options =>
{
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    // Replaces Identity's stamp validator, so run it first; then a deactivated account
    // loses its session on the next request instead of at the next stamp check.
    options.Events.OnValidatePrincipal = async context =>
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        if (context.Principal is null) return;
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.GetUserAsync(context.Principal);
        if (user is { IsActive: true }) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    };
    // The Vercel rewrite forwards with the Render host; relative redirects keep users on the public host.
    options.Events.OnRedirectToLogin = ctx =>
    {
        ctx.Response.Redirect(RelativeUri(ctx.RedirectUri));
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        ctx.Response.Redirect(RelativeUri(ctx.RedirectUri));
        return Task.CompletedTask;
    };
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // ic_did is always set by DeviceIdMiddleware before this policy runs. The shared
    // fallback label is deliberate: it fails closed and must never be replaced with the
    // client IP, which is unsafe for privacy and could block innocent students sharing campus NAT.
    options.AddPolicy("public-post", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Items["ic_did"] as string ?? "temporary-shared-partition",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromSeconds(60),
                QueueLimit = 0
            }));
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ClockService>();

builder.Services.AddSingleton<StatusResolver>();
builder.Services.AddScoped<WindowStatusLoader>();
builder.Services.AddScoped<StatusPostingService>();
builder.Services.AddScoped<MetricsService>();
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection(DemoOptions.SectionName));
builder.Services.Configure<SiteOptions>(builder.Configuration.GetSection(SiteOptions.SectionName));
builder.Services.AddHostedService<DataRetentionService>();
builder.Services.AddScoped<DemoDataService>();
builder.Services.AddHostedService<DemoRefreshService>();

builder.Services.AddSingleton<DeviceHasher>();
builder.Services.AddHttpClient("turnstile", client =>
    client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<TurnstileVerifier>();

builder.Services.Configure<SuspensionsOptions>(
    builder.Configuration.GetSection(SuspensionsOptions.SectionName));
builder.Services.AddHttpClient(SuspensionSourceFetcher.HttpClientName, client =>
    client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<SuspensionSourceFetcher>();
builder.Services.AddSingleton(sp =>
    new SuspensionClassifier(sp.GetRequiredService<IOptions<SuspensionsOptions>>().Value.Keywords));
builder.Services.AddHostedService<SuspensionPollingService>();

// Render injects PORT.
var port = Environment.GetEnvironmentVariable("PORT");
if (!builder.Environment.IsDevelopment() && port is not null)
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var app = builder.Build();
app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
// Health probe: no DB access; must bypass the HTTPS redirect.
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/healthz")
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        await context.Response.WriteAsync("ok");
        return;
    }
    await next();
});
_ = app.Services.GetRequiredService<DeviceHasher>();

// Migrations run in the container entrypoint in production (start.sh runs the EF bundle); the test host seeds through its fixture.
if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    if (app.Environment.IsDevelopment())
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    await DbSeeder.SeedAsync(scope.ServiceProvider);
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

// Empty 4xx/5xx responses (unknown window, bad link, rejected form) get a page with the layout.
app.UseStatusCodePagesWithReExecute("/Home/Status/{0}");

app.UseHttpsRedirection();
// Keep long-lived SignalR transports outside response compression.
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/hubs/status"),
    branch => branch.UseResponseCompression());
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl = context.Context.Request.Query.ContainsKey("v")
            ? "public, max-age=31536000, immutable"
            : "public, max-age=604800";
    }
});
app.Use(TagalogUrls.Rewrite);
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture("en"),
    SupportedCultures = [System.Globalization.CultureInfo.GetCultureInfo("en")],
    SupportedUICultures =
    [
        System.Globalization.CultureInfo.GetCultureInfo("en"),
        System.Globalization.CultureInfo.GetCultureInfo("fil")
    ],
    RequestCultureProviders =
    [
        new Microsoft.AspNetCore.Localization.CustomRequestCultureProvider(context => Task.FromResult(
            TagalogUrls.IsTagalogUrl(context) ? new Microsoft.AspNetCore.Localization.ProviderCultureResult("en", "fil") : null)),
        new Microsoft.AspNetCore.Localization.CookieRequestCultureProvider(),
        new Microsoft.AspNetCore.Localization.AcceptLanguageHeaderRequestCultureProvider()
    ]
});
app.UseRouting();
// On a conditional cache miss, let output caching store the full 200 before emitting a 304.
// Cache hits already handle If-None-Match themselves; no other routes are buffered.
app.Use(async (context, next) =>
{
    if (!HttpMethods.IsGet(context.Request.Method) ||
        !(context.Request.Path.Equals("/Board/Cards", StringComparison.OrdinalIgnoreCase) ||
          context.Request.Path.StartsWithSegments("/Board/Office", StringComparison.OrdinalIgnoreCase)) ||
        !context.Request.Headers.ContainsKey("If-None-Match"))
    {
        await next(context);
        return;
    }

    var candidates = context.Request.GetTypedHeaders().IfNoneMatch;
    var destination = context.Response.Body;
    using var body = new MemoryStream();
    context.Response.Body = body;
    try
    {
        await next(context);
    }
    finally
    {
        context.Response.Body = destination;
    }

    var etag = context.Response.GetTypedHeaders().ETag;
    if (context.Response.StatusCode == StatusCodes.Status200OK && etag is not null &&
        candidates is not null && candidates.Any(candidate =>
            candidate == Microsoft.Net.Http.Headers.EntityTagHeaderValue.Any ||
            candidate.Compare(etag, useStrongComparison: false)))
    {
        context.Response.StatusCode = StatusCodes.Status304NotModified;
        context.Response.ContentLength = null;
        context.Response.ContentType = null;
        return;
    }

    body.Position = 0;
    await body.CopyToAsync(destination, context.RequestAborted);
});
app.UseOutputCache();

app.UseMiddleware<DeviceIdMiddleware>();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Board}/{action=Index}/{id?}");

// Long polls end under the SignalR JS client's 100 s poll timeout and Vercel's 120 s proxied-request timeout.
app.MapHub<StatusHub>("/hubs/status", o => o.LongPolling.PollTimeout = TimeSpan.FromSeconds(80));


app.Run();

static string RelativeUri(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.PathAndQuery : uri;

public static class Roles {
    public const string Admin = "Admin";
    public const string OfficeRep = "OfficeRep";
}

public partial class Program { }