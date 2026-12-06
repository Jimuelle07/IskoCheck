# Architecture

How the IskoCheck application is put together: one ASP.NET Core MVC project, controllers + Razor views, SQL Server behind EF Core, a background poller for official suspensions, and a SignalR hub that nudges browsers to refetch. Every name, route and rule here is defined in [decisions.md](decisions.md); the requirements come from [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf). Data shapes are in [data-model.md](data-model.md) and behaviour per feature is in [features.md](features.md).

## Stack

| Layer | Choice | Notes |
|---|---|---|
| Runtime | .NET 10 (`net10.0`) | Verified with SDK 10.0.400 |
| Web | ASP.NET Core MVC | Controllers + Razor views; no page framework, no client SPA |
| Data | EF Core 10 with SQL Server provider | Code-first migrations in `Data/Migrations` |
| Database | SQL Server 2025 Express (`SQLEXPRESS`) local instance; Docker `mcr.microsoft.com/mssql/server:2025-latest` as alternative | Database `IskoCheck`; test database `IskoCheck_Test`; local-first (D2) |
| Auth | ASP.NET Core Identity | `ApplicationUser : IdentityUser` + `IsActive`; roles `Admin`, `OfficeRep` |
| Real-time | SignalR | Hub at `/hubs/status`, server-to-client only |
| Map | Leaflet 1.9.4 with OpenStreetMap tiles | Assets via LibMan in `wwwroot/lib/leaflet/` |
| Client assets | LibMan (`jsdelivr` provider) | `libman.json`; no Node toolchain |
| UI framework | Bootstrap 5 | From the MVC template; mobile-first, 360 px target |
| Feed parsing | `System.ServiceModel.Syndication`, `AngleSharp` | RSS/Atom and HTML sources respectively |
| Tests | xUnit + `Microsoft.AspNetCore.Mvc.Testing` | Unit tests with `FakeTimeProvider`, integration tests via `WebApplicationFactory<Program>` |

## Solution layout

```
IskoCheck.sln
├── .config/dotnet-tools.json          # dotnet-ef local tool manifest
├── .github/                           # CI workflows, issue and PR templates
├── data/                              # reference data (PUP Main Campus offices), see data/README.md
├── docs/                              # this documentation set
├── web/
│   ├── Program.cs                 # DI, pipeline, migrate + seed, hub mapping
│   ├── libman.json
│   ├── appsettings.json
│   ├── appsettings.Development.json
│   ├── Areas/
│   │   ├── Admin/{Controllers,Views}    # offices, windows, users, settings, suspensions, metrics
│   │   └── Rep/{Controllers,Views}      # status posting
│   ├── Controllers/               # Board, Window, Map, Account
│   ├── Data/
│   │   ├── AppDbContext.cs
│   │   ├── DbSeeder.cs
│   │   └── Migrations/
│   ├── Hubs/StatusHub.cs
│   ├── Middleware/                # DeviceIdMiddleware
│   ├── Models/                    # EF entities + enums
│   ├── Services/                  # ClockService, StatusResolver, ReliabilityService, DeviceHasher
│   │   └── Suspensions/           # options, source fetcher and parser, classifier, poller
│   ├── ViewModels/                # one folder per feature
│   │   ├── Account/  Admin/  Board/  Rep/  Window/
│   │   └── Shared/                # WindowStatusView (resolver output), ErrorViewModel
│   ├── Views/                     # shared layout, board, window, map, account
│   └── wwwroot/
│       ├── css/, js/, img/        # site.css, board.js, site.js, map.js, logo
│       └── lib/                   # Bootstrap, jQuery, validation, Leaflet, SignalR (restored by LibMan, not committed)
└── tests/               # xUnit
    ├── Fixtures/                  # web app factory, database fixture, helpers, Rss/ feed fixtures
    ├── Integration/
    └── Unit/
```

One web project carries controllers, views, data access and services. There is no separate Core/Infrastructure assembly at this size; the folder boundaries above are the seams if one is ever split out.

## Request flow

```mermaid
flowchart LR
    B["Browser: board, window details, map"] --> MW["Middleware: DeviceIdMiddleware, public-post limiter"]
    MW --> C["Controllers: Board, Window, Map, Account, Rep, Admin"]
    C --> S["Services: StatusResolver, ReliabilityService, MetricsService, ClockService"]
    C --> DB["AppDbContext"]
    S --> DB
    DB --> SQL["SQL Server 2025 (local instance or Docker)"]
    P["SuspensionPollingService"] --> CL["SuspensionClassifier"]
    CL --> P
    P --> SRC["Official sources: PUP, DepEd, PCO"]
    P --> DB
    P --> HUB["StatusHub at /hubs/status"]
    C --> HUB
    HUB --> B
    SEED["DbSeeder at startup"] --> DB
```

Reads happen within the request: a controller loads the relevant rows through `AppDbContext` with async EF queries, hands them to a service, and renders a Razor view or JSON. The only writers outside the request pipeline are `DbSeeder` (startup) and `SuspensionPollingService` (background). The poller pushes `suspensionChanged` after an insert so open browsers refetch.

## Data access conventions

The references are the [EF Core in ASP.NET Core MVC: Product Catalog lab with SQL Server 2025](guides/ef-core-mvc-sql-server-2025-guide.pdf) and [Entity Framework Core in ASP.NET Core MVC slides](guides/ef-core-mvc-slides.pdf). Their `CatalogContext` and `Product` names are demo names; this project uses `AppDbContext` and its own entities and custom Razor views, not `dotnet-aspnet-codegenerator` scaffolding.

- Register `AppDbContext` with `AddDbContext` and `UseSqlServer`, scoped per request. Read `DefaultConnection` from configuration and throw if it is missing.
- LINQ queries that return entities for read-only use call `AsNoTracking()`; `Select` projections into view models or anonymous types are already untracked and need no `AsNoTracking()`. Queries execute asynchronously with `ToListAsync()` or `FirstOrDefaultAsync()`. Return `NotFound()` when a requested key is missing.
- Writes use `Add` / `Update` / `Remove`, then `SaveChangesAsync()`, then redirect (Post/Redirect/Get). Keep antiforgery on form POSTs and limit binding to allowed fields through view models or explicit allowlists.
- Change the schema only through migrations in `web/Data/Migrations`: run `dotnet ef migrations add <Name> --project web --output-dir Data/Migrations -- --environment Development` and `dotnet ef database update --project web -- --environment Development` from the repository root. Inspect `Up` / `Down`; the model snapshot is the baseline. The Development argument loads user-secrets.
- Store connection secrets only in user-secrets, never committed configuration. Use placeholders in shared commands and screenshots.

## Services

| Service | Responsibility |
|---|---|
| `ClockService` | Single source of time: `DateOnly Today()` for the Manila service day and `DateTime ToManila(DateTime utc)`; wraps the injected `TimeProvider`. |
| `StatusResolver` | Pure function from a `ServiceWindow`, latest official post, active suspension, latest queue report, report count and settings to a `WindowStatusView`; decides `Suspended (official)`, `Unconfirmed today` / `No official post yet`, the official `Open`/`Limited`/`Closed` state, and the separate `Student-reported` block. Shared by the board, window details and map pins. |
| `ReliabilityService` | Aggregates confirmations per office over the last 30 service days into the percentage or the "not enough" text; recomputed per request. |
| `SuspensionPollingService` | `BackgroundService` on a 10-minute `PeriodicTimer` plus a startup run; fetches enabled sources, delegates classification, inserts new suspensions, broadcasts `suspensionChanged`. |
| `SuspensionClassifier` | Decides whether a feed item is a suspension, its `Type`, its effective Manila day (including `tomorrow`/`bukas`) and its `ExternalId`. |
| `MetricsService` | Computes the Monday-start weekly metrics: pre-trip checks, office post days, median status age and decision mix. |
| `DeviceIdMiddleware` | Issues the `ic_did` cookie when absent and puts the id in `HttpContext.Items["ic_did"]` for the rate limiter and device hashing. |
| `DbSeeder` | Applies the seed admin (from user-secrets) and, in Development, two offices with their windows; skips with a warning when secrets are missing. |

## Middleware and pipeline order

`Program.cs` registers the pipeline in this order, which is load-bearing:

1. Exception handler / HSTS (non-Development).
2. `UseHttpsRedirection`.
3. Brotli/Gzip response compression, excluding `/hubs/status`; HTML compression is acceptable because antiforgery request tokens are re-randomized per response.
4. `UseStaticFiles` for `wwwroot` — versioned assets cache immutably for one year; unversioned assets cache for one week.
5. `UseRouting`.
6. `DeviceIdMiddleware` — it must run before the rate limiter so the `public-post` policy has an `ic_did` partition key on a first-visit POST.
7. `UseRateLimiter` with the `public-post` policy: fixed window, 30 POSTs per minute per device.
8. `UseAuthentication`, then `UseAuthorization`.
9. Endpoint mapping: area and default controller routes, `MapHub<StatusHub>("/hubs/status")`.

Startup also runs `Database.MigrateAsync()` and `DbSeeder` in Development before the first request is served.

## Real-time

- Hub: `Hubs/StatusHub.cs`, endpoint `/hubs/status`, anonymous, no groups, no client-to-server methods.
- Events: `windowUpdated(int serviceWindowId)` after an `OfficeStatus` or `QueueReport` save; `suspensionChanged()` after a suspension insert.
- Board client `wwwroot/js/board.js`: on either event refetches `GET /Board/Cards`, debounced 1 s, and swaps the cards container; also refetches every 60 s regardless.
- Map client `wwwroot/js/map.js`: same triggers, refetching `GET /Map/Pins`.
- Both use `withAutomaticReconnect()`. The 60 s poll is the correctness backstop: staleness flips happen with no write and therefore no event, and a dropped socket must not freeze the board.

## Security

- **Roles.** `Admin` and `OfficeRep`. Every controller in `Areas/Admin` and `Areas/Rep` is `[Authorize]` with the matching role. Public controllers are anonymous by design.
- **Rep posting.** `POST /Rep/Status/Post` re-checks server-side that the user holds `OfficeRep`, is `IsActive`, and has a `RepWindowAssignment` for the target window. Failure returns 403 and saves nothing.
- **Antiforgery.** `[ValidateAntiForgeryToken]` on every POST action, including logout. No form posts without a token.
- **Rate limiting.** The `public-post` policy covers all anonymous POST actions (queue report, confirmation, decision) keyed on `ic_did`.
- **Login.** Identity lockout on repeated failures. The login `returnUrl` is honoured only when `Url.IsLocalUrl` is true, so no open redirect.
- **Device identity.** `ic_did` is HttpOnly and SameSite=Lax. Only its salted SHA-256 (`DeviceHash`) is stored; IP addresses and raw cookie values are never persisted.
- **Rendering.** Feed titles and notes are written through Razor encoding only; `Html.Raw` is never used for user or feed content. Manual `SourceUrl` must be an absolute https URL and is rendered with `rel="noopener noreferrer"`.
- **Outbound fetching.** The poller only requests URLs from `Suspensions:Sources` in configuration; no request parameter ever becomes a fetch target.
- **Hub.** Read-only broadcast: clients send nothing and receive no data beyond an id or a change signal, so the event payloads expose nothing.
- **Secrets.** `Seed:*`, `Device:Salt` and the Docker SA password live only in user-secrets or environment variables, never in `appsettings*.json`.
- **Privacy.** Public view models carry no user name, email or `PostedByUserId`. The schema has no payment, fee or amount field (FR-014), and public pages are checked for identity leakage (FR-013).

## Configuration keys

`appsettings.json` (safe defaults, committed) and user-secrets (secrets, per machine):

| Key | Where | Meaning |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `appsettings.Development.json`; overridable in user-secrets | SQL Server 2025 Express at `localhost\SQLEXPRESS`, Windows authentication, database `IskoCheck`; local `Encrypt=True;TrustServerCertificate=True` (D2). |
| `Suspensions:PollMinutes` | `appsettings.json` | Poller interval in minutes; `10`. |
| `Suspensions:Sources` | `appsettings.json` | Array of `{ Name, SourceKind, Url, Format, ItemSelector, Enabled }`. |
| `Suspensions:Keywords` | `appsettings.json` | Case-insensitive keyword lists for suspension, area and level terms. |
| `Seed:AdminEmail` | user-secrets only | Bootstrap admin address used by `DbSeeder`. |
| `Seed:AdminPassword` | user-secrets only | Bootstrap admin password used by `DbSeeder`. |
| `Device:Salt` | user-secrets only | Salt for `DeviceHash`; missing in Development falls back to `dev-salt` with a warning. |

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
      },
      {
        "Name": "DepEd News",
        "SourceKind": "DepEd",
        "Url": "https://www.deped.gov.ph/feed/",
        "Format": "Rss",
        "ItemSelector": null,
        "Enabled": true
      },
      {
        "Name": "PCO News Releases",
        "SourceKind": "Malacanang",
        "Url": "https://pco.gov.ph/news_releases/",
        "Format": "Html",
        "ItemSelector": "article h2 a",
        "Enabled": false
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

PCO is disabled after 403 responses; PUP and DepEd remain enabled. Use manual entry at `/Admin/Suspensions/Create` for the PCO gap. See [D5](decisions.md#d5-suspension-auto-poll-every-10-minutes-plus-add-only-manual-entry) for the verification and re-enabling requirements.

## Deployment scope

Local-first: building, running and testing use a local SQL Server 2025 instance or container and need no cloud service; there is no hosting configuration. `docs/setup.md` covers SQL Server 2025 Express (`SQLEXPRESS`), the Developer-edition default-instance override and the Docker fallback, and `docs/roadmap.md` sequences the build. Hosting, including the FSD's free-tier risk R-06, is decided separately before any pilot.
