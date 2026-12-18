# Architecture

How the IskoCheck application is put together: one ASP.NET Core MVC project, controllers + Razor views, PostgreSQL behind EF Core, a background poller for official suspensions, and a SignalR hub that nudges browsers to refetch. Names, routes and rules are described throughout this documentation; the requirements come from [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf). Data shapes are in [data-model.md](data-model.md) and behaviour per feature is in [features.md](features.md).

## Stack

| Layer | Choice | Notes |
|---|---|---|
| Runtime | .NET 10 (`net10.0`) | Verified with SDK 10.0.400 |
| Web | ASP.NET Core MVC | Controllers + Razor views; no page framework, no client SPA |
| Data | EF Core 10 with Npgsql and optional SQL Server provider | PostgreSQL migrations in `Data/Migrations`; SQL Server migrations in `Data/SqlServerMigrations` |
| Database | PostgreSQL 17 locally and in CI; Neon in production; SQL Server is an opt-in provider | `Database:Provider` selects `Postgres` (default) or `SqlServer` |
| Auth | ASP.NET Core Identity | `ApplicationUser : IdentityUser` + `IsActive`; roles `Admin`, `OfficeRep` |
| Real-time | SignalR | Hub at `/hubs/status`, server-to-client only |
| Hosting | Render free Docker service + Neon PostgreSQL | Singapore; Vercel external rewrite is an informal alternate host (D15/D16) |
| Map | MapLibre GL JS 5.6.0 with OpenFreeMap style | Public campus map supports 2D/3D and WebGL fallback; Leaflet 1.9.4 is used only on the admin office-pin page. Assets via LibMan |
| Client assets | LibMan (`jsdelivr` provider) | `libman.json`; no Node toolchain |
| UI framework | Bootstrap 5 | From the MVC template; mobile-first, 360 px target |
| Feed parsing | `System.ServiceModel.Syndication`, `AngleSharp` | RSS/Atom and HTML sources respectively |
| Tests | NUnit + `Microsoft.AspNetCore.Mvc.Testing` | Unit tests with `FakeTimeProvider`, integration tests via `WebApplicationFactory<Program>` |

## Solution layout

```
IskoCheck.sln
├── .config/dotnet-tools.json          # dotnet-ef local tool manifest
├── .github/                           # CI workflows, issue and PR templates
├── data/                              # reference data (PUP Main Campus offices), see data/README.md
├── docs/                              # this documentation set
├── web/
│   ├── Program.cs                 # DI, pipeline, startup seed, hub mapping
│   ├── libman.json
│   ├── appsettings.json
│   ├── appsettings.Development.json
│   ├── Areas/
│   │   ├── Admin/{Controllers,Views}    # status posting, offices, windows, users, settings, suspensions, metrics
│   │   └── Rep/{Controllers,Views}      # status posting
│   ├── Controllers/               # Board, Window, Map, Account
│   ├── Data/
│   │   ├── AppDbContext.cs
│   │   ├── DbSeeder.cs
│   │   ├── Migrations/            # PostgreSQL
│   │   └── SqlServerMigrations/   # SQL Server
│   ├── Hubs/StatusHub.cs
│   ├── Middleware/                # SecurityHeadersMiddleware, DeviceIdMiddleware
│   ├── Models/                    # EF entities + enums
│   ├── Services/                  # status loading/posting, metrics, campus bounds, clock, device hashing
│   │   └── Suspensions/           # options, source fetcher and parser, classifier, poller
│   ├── ViewModels/                # one folder per feature
│   │   ├── Account/  Admin/  Board/  Rep/  Window/
│   │   └── Shared/                # WindowStatusView (resolver output), ErrorViewModel
│   ├── Views/                     # shared layout, board, window, map, account
│   └── wwwroot/
│       ├── css/, js/, img/        # site.css, board.js, status-refresh.js, map.js, logo
│   │   └── lib/                   # Bootstrap, jQuery, validation, MapLibre, Leaflet, SignalR (restored by LibMan, not committed)
└── tests/               # NUnit
    ├── Fixtures/                  # web app factory, database fixture, helpers, Rss/ feed fixtures
    ├── Integration/
    └── Unit/
```

One web project carries controllers, views, data access and services. There is no separate Core/Infrastructure assembly at this size; the folder boundaries above are the seams if one is ever split out.

## Request flow

```mermaid
flowchart LR
    B["Browser: board, window details, map"] --> HOST["Render; optional Vercel rewrite"]
    HOST --> MW["Middleware: forwarded headers, security headers, health, localization, cache, device id, rate limiter, auth"]
    MW --> C["Controllers: Board, Window, Map, Account, Rep, Admin"]
    C --> S["Services: WindowStatusLoader, StatusResolver, StatusPostingService, MetricsService"]
    C --> DB["AppDbContext"]
    S --> DB
    DB --> PG["PostgreSQL or optional SQL Server"]
    P["SuspensionPollingService"] --> CL["SuspensionClassifier"]
    CL --> P
    P --> SRC["Official source: PUP"]
    P --> DB
    P --> BC["BroadcastCoalescer: evict board cache, broadcast changes"]
    C --> BC
    S --> BC
    BC --> HUB["StatusHub at /hubs/status"]
    HUB --> B
    SEED["DbSeeder at startup"] --> DB
```

Reads use async EF queries and render Razor views, HTML fragments or JSON. The board initially renders active office headers, collapsed by default; expanding an office fetches its windows from `GET /Board/Office/{id}`. `GET /Board/Cards` refreshes the suspension banner and office headers, not window cards. Expanded offices survive refreshes. Map pins omit offices with missing or off-campus coordinates and group offices at identical coordinates. Reps and admins write official posts through `StatusPostingService`; controllers retain authorization checks. After writes, `BroadcastCoalescer` evicts the board cache and signals browsers to refetch. Startup seeding and the background suspension poller also write through `AppDbContext`.

## Data access conventions

`AppDbContext` is shared by both providers. Set `Database:Provider` to `Postgres` (default) or `SqlServer`; PostgreSQL uses `Data/Migrations`, SQL Server uses `Data/SqlServerMigrations`. Keep migration sets provider-specific.
The references are the [EF Core MVC product catalog lab](guides/ef-core-mvc-sql-server-2025-guide.pdf) and [Entity Framework Core in ASP.NET Core MVC slides](guides/ef-core-mvc-slides.pdf). Their `CatalogContext` and `Product` names are demo names; this project uses `AppDbContext` and its own entities and custom Razor views, not `dotnet-aspnet-codegenerator` scaffolding. Database-specific guidance is superseded by D13.

- Register `AppDbContext` with `UseNpgsql` by default or `SqlServerAppDbContext` with `UseSqlServer` when `Database:Provider=SqlServer`. Read `DefaultConnection` from configuration and throw if it is missing.
- LINQ queries that return entities for read-only use call `AsNoTracking()`; `Select` projections into view models or anonymous types are already untracked and need no `AsNoTracking()`. Queries execute asynchronously with `ToListAsync()` or `FirstOrDefaultAsync()`. Return `NotFound()` when a requested key is missing.
- Writes use `Add` / `Update` / `Remove`, then `SaveChangesAsync()`, then redirect (Post/Redirect/Get). Keep antiforgery on form POSTs and limit binding to allowed fields through view models or explicit allowlists.
- Change the schema only through the matching provider's migrations: PostgreSQL in `web/Data/Migrations`, SQL Server in `web/Data/SqlServerMigrations`. Use the matching DbContext and output directory for EF commands; inspect `Up` / `Down` and its snapshot. Development configuration loads user-secrets.
- Store connection secrets only in user-secrets, never committed configuration. Use placeholders in shared commands and screenshots.

## Services

| Service | Responsibility |
|---|---|
| `ClockService` | Single source of time: `DateOnly Today()` for the Manila service day and `DateTime ToManila(DateTime utc)`; wraps the injected `TimeProvider`. |
| `StatusResolver` | Pure function from a `ServiceWindow`, latest official post, active suspension, latest queue report, report count and settings to a `WindowStatusView`; decides `Suspended (official)`, `Unconfirmed today` / `No official post yet`, the official `Open`/`Limited`/`Closed` state, and the separate `Student-reported` block. Shared by the board, window details and map pins. |
| `WindowStatusLoader` | Loads window data, latest posts/reports, suspensions and settings for the resolver; shared by public and admin views. |
| `StatusPostingService` | Shared rep/admin posting path: inserts all requested window posts in one save, then signals `windowUpdated` for one window or `boardChanged` for several. Admin posts use source label `Admin`. |
| `BroadcastCoalescer` | Evicts the `board` output-cache tag on writes; coalesces `windowUpdated` per window over 5 s with a trailing send. `BoardChangedAsync` immediately broadcasts structural changes and bulk posts; `SuspensionChangedAsync` signals suspension changes. |
| `CampusBounds` | Shared office-location validation and public/admin map extent: south `14.5962`, west `121.0037`, north `14.6000`, east `121.0115` (OSM building-centroid extent plus about 45 m). |
| `DataRetentionService` | Daily background service that automatically deletes `QueueReports`, `Confirmations` and `UsageEvents` older than 90 days. Metrics are limited to the last three months of retained data. |
| `SuspensionPollingService` | `BackgroundService` on a 10-minute `PeriodicTimer` plus a startup run; fetches enabled sources, delegates classification, inserts new suspensions, broadcasts `suspensionChanged`. |
| `SuspensionClassifier` | Decides whether a feed item is a suspension, its `Type`, its effective Manila day (including `tomorrow`/`bukas`) and its `ExternalId`. |
| `MetricsService` | Computes Monday-start weekly pre-trip checks, office post days/ratios, median status age and decision mix. Excludes posts by users holding the `Admin` role from post-day and status-age metrics (FR-015). |
| `DeviceIdMiddleware` | Issues the `ic_did` cookie when absent and puts the id in `HttpContext.Items["ic_did"]` for the rate limiter and device hashing. |
| `CultureCookie` | Writes the one-year culture cookie; used by `LanguageController` and by `TagalogUrls` so later pages stay in the chosen language. |
| `TagalogUrls` | Rewrites only the indexable `/tl` paths and makes them render in Filipino. |
| `OfficeHours` | Parses admin-entered hours text such as `Tue–Sat, 8:00 AM–5:00 PM`; `StatusResolver` uses it for outside-hours display, and the board and map use the open days for the office-hours notification. |
| `ProjectTeam` | The four team members shown on the privacy page and in its structured data. |
| `DbSeeder` | Ensures roles and settings exist, bootstraps an admin from `Seed:*` when none holds the role, and seeds two offices/four windows only in Development. Missing admin credentials log a warning without preventing other seed data. |

## Middleware and pipeline order

`Program.cs` registers the pipeline in this order, which is load-bearing:

1. `UseForwardedHeaders` trusts forwarded client IP and scheme from the hosting proxy.
2. `SecurityHeadersMiddleware` sets `nosniff`, `X-Frame-Options: DENY`, the referrer policy and, outside Development, the Content Security Policy.
3. `/healthz` returns `ok` without database access, before HTTPS redirection.
4. Exception handler and HSTS outside Development; then status-code page re-execution.
5. `UseHttpsRedirection`.
6. Brotli/Gzip response compression, excluding `/hubs/status`; HTML compression is acceptable because antiforgery request tokens are re-randomized per response.
7. `UseStaticFiles` for `wwwroot` — versioned assets cache immutably for one year; unversioned assets cache for one week.
8. `TagalogUrls.Rewrite`: `/tl` (or `/tl/`), `/tl/Map`, `/tl/Privacy`, `/tl/Office/{id}` and `/tl/Window/{id}` drop the prefix, render in Tagalog with their own canonical URL and `hreflang` links, and set the culture cookie so live fragments and later pages stay in Tagalog. Any other `/tl` path is a 404.
9. `UseRequestLocalization`: a `/tl` URL first, then the culture cookie, then `Accept-Language`; UI cultures are `en` (default) and `fil`.
10. `UseRouting`.
11. Conditional-GET middleware scoped to `/Board/Cards` and `/Board/Office/{id}`, then `UseOutputCache`. On a conditional cache miss, the middleware lets output caching store the full response before converting a matching ETag to 304; cache hits handle validators directly.
12. `DeviceIdMiddleware` — before the rate limiter so `public-post` has an `ic_did` partition key on a first-visit POST.
13. `UseRateLimiter`: fixed window, 30 public POSTs per minute per device.
14. `UseAuthentication`, then `UseAuthorization`.
15. Area/default controller routes and `/hubs/status` endpoint mapping.

Before serving requests (after the `/healthz` registration), Development runs `Database.MigrateAsync()`. All non-Testing environments run `DbSeeder`; the test fixture owns test seeding. In production, the container entrypoint runs the EF migration bundle when `MIGRATIONS_CONNECTION` is set, then starts the app. Identity data-protection keys persist in the application database so authentication cookies survive container restarts.

## Real-time

- Hub: `Hubs/StatusHub.cs`, endpoint `/hubs/status`, anonymous, no groups, no client-to-server methods.
- Events: `windowUpdated(int serviceWindowId)` after a single-window official post or queue report, coalesced per window over 5 s; `suspensionChanged()` after a suspension insert; `boardChanged()` after admin office/window/settings changes or a multi-window status post.
- Board client `wwwroot/js/board.js` uses `status-refresh.js` to debounce events (normally 1 s), refetch `/Board/Cards` and reload expanded offices as needed. Both board fragment endpoints use the 60 s `board` output-cache policy, strong content-hash ETags and write-triggered cache eviction. The client sends `If-None-Match` and skips redraw on 304.
- Map client `wwwroot/js/map.js` responds to the same events by refetching `/Map/Pins`.
- On `*.vercel.app`, clients use LongPolling only because rewrites do not forward WebSocket upgrades. Elsewhere they allow WebSockets and LongPolling; SSE is excluded. Server long polls end after 80 s.
- Clients use `withAutomaticReconnect()`, refresh after reconnection, and retry initial/exhausted connections. The refresh backstop is 5 min while connected and 60 s otherwise: staleness and service-day changes need no database write, and disconnected clients must still refresh.

## Security

- **Roles.** `Admin` and `OfficeRep`. Every controller in `Areas/Admin` and `Areas/Rep` is `[Authorize]` with the matching role. Public controllers are anonymous by design.
- **Rep posting.** `POST /Rep/Status/Post` re-checks server-side that the user holds `OfficeRep`, is `IsActive`, and has a `RepWindowAssignment` for the target window. Failure returns 403 and saves nothing.
- **Antiforgery.** `[ValidateAntiForgeryToken]` on every POST action, including logout. No form posts without a token.
- **Rate limiting.** The `public-post` policy covers all anonymous POST actions (queue report, confirmation, decision) keyed on `ic_did`.
- **Login.** Identity lockout on repeated failures. The login `returnUrl` is honoured only when `Url.IsLocalUrl` is true, so no open redirect.
- **Proxy redirects.** Identity login and access-denied challenges use relative locations, keeping users on their current host through the Vercel rewrite.
- **Device identity.** `ic_did` is HttpOnly and SameSite=Lax. Only its salted SHA-256 (`DeviceHash`) is stored; IP addresses and raw cookie values are never persisted. Student sign-in uses cookie `ic_student` (scheme `Student`) with only the `student` claim, hex SHA-256 of `google:` + Google subject + `Device:Salt`; no name or email is stored. `QueueReport.StudentHash` is nullable and indexed with `(ServiceWindowId, CreatedAtUtc)`, alongside the 64-character salted Google-subject hash for signed-in reports.
- **Rendering.** Feed titles and notes are written through Razor encoding only; `Html.Raw` is never used for user or feed content. Manual `SourceUrl` must be an absolute https URL and is rendered with `rel="noopener noreferrer"`.
- **Outbound fetching.** The poller only requests URLs from `Suspensions:Sources` in configuration; no request parameter ever becomes a fetch target.
- **Hub.** Read-only broadcast: clients send nothing and receive no data beyond an id or a change signal, so the event payloads expose nothing.
- **Secrets.** `Seed:*`, `Device:Salt` and production database credentials live only in user-secrets or environment variables, never in `appsettings*.json`.
- **Privacy.** Public view models carry no user name, email or `PostedByUserId`. The schema has no payment, fee or amount field (FR-014), and public pages are checked for identity leakage (FR-013).

## Configuration keys

Committed `appsettings*.json` provide safe defaults. Local secrets use user-secrets; production secrets use Render environment variables. Nested keys use `__` in environment variables.

| Key | Where | Meaning |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `appsettings.Development.json`; overridable in user-secrets or environment variables | `Host=localhost;Port=5432;Database=IskoCheck;Username=postgres;Password=postgres` locally; pooled Neon connection in production (D13). |
| `Database:Provider` | environment variable `Database__Provider`, or the `sqlserver` launch profile | `Postgres` by default, or `SqlServer`; any other value fails startup. |
| `Suspensions:PollMinutes` | `appsettings.json` | Poller interval in minutes; `10`. |
| `Suspensions:Sources` | `appsettings.json` | Array of `{ Name, SourceKind, Url, Format, ItemSelector, Enabled }`. |
| `Suspensions:Keywords` | `appsettings.json` | Case-insensitive keyword lists for suspension, area and level terms. |
| `Seed:AdminEmail` | user-secrets / `Seed__AdminEmail` | Bootstrap admin address; remove from production after initial setup. |
| `Seed:AdminPassword` | user-secrets / `Seed__AdminPassword` | Bootstrap admin password; remove from production after initial setup. |
| `Device:Salt` | user-secrets / `Device__Salt` | Salt for device and student subject hashes; Development falls back to `dev-salt` with a warning; required outside Development. |
| `Google:ClientId` | user-secrets / `Google__ClientId`; Render `Google__ClientId` | Google OAuth client id; required in Production, sign-in disabled when unconfigured in Development/Testing. |
| `Google:ClientSecret` | user-secrets / `Google__ClientSecret`; Render `Google__ClientSecret` | Google OAuth client secret; required in Production, sign-in disabled when unconfigured in Development/Testing. |
| `Turnstile:SiteKey` | user-secrets / `Turnstile__SiteKey`; Render `Turnstile__SiteKey` | Client widget site key; Development/Testing default is Cloudflare's always-pass test site key `1x00000000000000000000AA`; Production requires it. |
| `Turnstile:SecretKey` | user-secrets / `Turnstile__SecretKey`; Render `Turnstile__SecretKey` | Server verification secret; Development/Testing default is Cloudflare's always-pass test secret `1x0000000000000000000000000000000AA`; Production requires it. |
| `MIGRATIONS_CONNECTION` | Container environment | Direct Neon connection for the startup EF migration bundle; when unset, the entrypoint skips migrations. |
| `ASPNETCORE_ENVIRONMENT` | Render environment | `Production` in `render.yaml`. |
| `PORT` | Injected by Render | Non-Development app binds HTTP on `0.0.0.0` at this port. |

Sample `Suspensions` section:

```json
{
  "Suspensions": {
    "PollMinutes": 10,
    "Sources": [
      {
        "Name": "PUP Announcements",
        "SourceKind": "Pup",
        "Url": "https://www.pup.edu.ph/rss/announcements/?go=41",
        "Format": "Rss",
        "ItemSelector": null,
        "Enabled": true
      }
    ],
    "Keywords": {
      "Suspension": ["suspension", "suspended", "suspends", "walang pasok", "no classes"],
      "Area": ["Manila", "Metro Manila", "NCR", "nationwide", "PUP", "Sta. Mesa"],
      "Level": ["all levels", "college", "tertiary", "government work", "work in government"]
    }
  }
}
```

Only PUP is polled. DepEd and Malacañang announcements are entered manually at `/Admin/Suspensions/Create`.
`SeoController` also serves `/robots.txt`, `/sitemap.xml` and `/llms.txt`; the sitemap includes canonical English and Tagalog indexable URLs. IndexNow key verification is served as a static file from `wwwroot`.

## Deployment scope

Local development and CI use PostgreSQL 17; see [setup.md](setup.md). Production runs one free Docker web service on Render in Singapore with Neon PostgreSQL (D13/D15). `render.yaml` deploys `main` after checks pass and probes `/healthz`; the container runs migrations before starting, including after waking from sleep. Render free sleeps after 15 idle minutes, so a first request can incur a cold start. A Vercel project (configured only in Vercel, not in this repository) rewrites all paths to Render, but `https://iskocheck.vercel.app` is informal only: published links and QR codes use `https://iskocheck.onrender.com/`. See [deployment.md](deployment.md) for the runbook.
