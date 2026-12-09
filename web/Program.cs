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

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddSignalR();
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

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString));
    
builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // ic_did is always set by DeviceIdMiddleware before this policy runs. The shared
    // fallback label is deliberate: it fails closed and must never be replaced with the
    // client IP (D8: privacy, and campus NAT would block innocent students).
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
builder.Services.AddScoped<MetricsService>();

builder.Services.AddSingleton<DeviceHasher>();

builder.Services.Configure<SuspensionsOptions>(
    builder.Configuration.GetSection(SuspensionsOptions.SectionName));
builder.Services.AddHttpClient(SuspensionSourceFetcher.HttpClientName, client =>
    client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<SuspensionSourceFetcher>();
builder.Services.AddSingleton(sp =>
    new SuspensionClassifier(sp.GetRequiredService<IOptions<SuspensionsOptions>>().Value.Keywords));
builder.Services.AddHostedService<SuspensionPollingService>();

var app = builder.Build();
_ = app.Services.GetRequiredService<DeviceHasher>();

// Local-only phase: bring the schema up to date and seed before serving requests.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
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
app.UseRouting();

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

app.MapHub<StatusHub>("/hubs/status");


app.Run();

public static class Roles {
    public const string Admin = "Admin";
    public const string OfficeRep = "OfficeRep";
}

public partial class Program { }