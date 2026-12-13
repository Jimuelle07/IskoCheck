# Decisions

Architecture decision record for IskoCheck. Each entry captures the context, the decision taken, and the consequence the team must live with. These decisions are binding for every other document in `docs/`; where a name, route, entity or rule appears elsewhere, it comes from here. The source requirements are in [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf).

## D1 MVC on .NET 10, single web project

**Context.** The team is small, the app is a handful of server-rendered screens plus two JSON endpoints, and the FSD asks for a mobile web app, not a SPA.

**Decision.** ASP.NET Core MVC on `net10.0`, controllers + Razor views, in one web project `IskoCheck.Web` inside `IskoCheck.sln`. No separate Core/Infrastructure project at MVP size; folders (`Controllers`, `Areas`, `Models`, `ViewModels`, `Views`, `Data`, `Services`, `Hubs`, `wwwroot`) carry the structure.

**Consequence.** One deployable unit, one DI container, one test project. A second project can be split out later without changing names in this record. The solution file is created with `--format sln` so older IDEs can open it.

Rejected: Razor Pages (page-centric model fits poorly with the shared `StatusResolver` and partial refresh needed by the board), Blazor (client-side interactivity is not required, and the team wants plain MVC views for the 360 px mobile target).

## D2 SQL Server 2025, local-first

Superseded by D13.

**Context.** The FSD targets a free hosting tier (R-06), but the app is local-first: developers build, run and test on their own machines without a cloud service. The team runs SQL Server 2025 Express locally, and the course references, [EF Core in ASP.NET Core MVC: Product Catalog lab with SQL Server 2025](guides/ef-core-mvc-sql-server-2025-guide.pdf) and [Entity Framework Core in ASP.NET Core MVC slides](guides/ef-core-mvc-slides.pdf), target SQL Server 2025.

**Decision.** Microsoft SQL Server 2025 (17.x) for all environments in this phase. Default is SQL Server 2025 Express, named instance `SQLEXPRESS`, Windows authentication, database `IskoCheck`. `ConnectionStrings:DefaultConnection` in `web/appsettings.Development.json` is `Server=localhost\SQLEXPRESS;Database=IskoCheck;Trusted_Connection=True;MultipleActiveResultSets=true;Encrypt=True;TrustServerCertificate=True` (escape the instance backslash as `localhost\\SQLEXPRESS` in JSON). SQL Server 2025 Developer edition installed as the default instance uses a user-secrets override with `Server=localhost` and the remaining settings unchanged. LocalDB is removed because the team's installation uses the SQL Server 2019 engine, not 2025.

macOS/Linux or machines without a Windows installation use `mcr.microsoft.com/mssql/server:2025-latest` locally on port 1433, with `Server=localhost,1433;Database=IskoCheck;User ID=sa;Password=<StrongPass!1>;Encrypt=True;TrustServerCertificate=True` stored through user-secrets, never committed. `TrustServerCertificate=True` is for local instances only; shared or remote servers require a trusted certificate and `TrustServerCertificate=False`. CI uses a `mcr.microsoft.com/mssql/server:2025-latest` container. EF Core code-first migrations live in `web/Data/Migrations`; in Development the app calls `Database.MigrateAsync()` at startup and then `DbSeeder`.

**Consequence.** No hosting or deployment work in this phase. The FSD's free-tier hosting (R-06) is revisited before the pilot; if the chosen host cannot run SQL Server, that becomes a new decision (D13) and this record is amended. Integration tests get their own database `IskoCheck_Test` on the same instance.

Rejected: PostgreSQL (team has no operational experience with it and no local instance), SQLite (file-based, would diverge from the SQL Server used for behaviour such as filtered indexes and date handling), MySQL (not the engine used by the course guides or the team's installed tooling; would diverge from SQL Server behaviour such as filtered indexes).

## D3 SignalR with a 60-second refresh fallback

**Context.** FR-001 and FR-008 require a rep's post and an official suspension to appear on other students' screens quickly. The FSD does not specify a transport.

**Decision.** A SignalR hub at `/hubs/status` with server-to-client events only: `windowUpdated(int serviceWindowId)` after an `OfficeStatus` or `QueueReport` save, and `suspensionChanged()` after a suspension insert. Clients send nothing, the hub has no groups and no auth. `wwwroot/js/board.js` and `wwwroot/js/map.js` refetch `GET /Board/Cards` and `GET /Map/Pins` on either event, debounced 1 s, and also refetch every 60 s unconditionally.

**Consequence.** The 60 s poll covers staleness flips (a post crossing the threshold with no write), dropped connections and SignalR reconnects, so correctness never depends on the socket. The cost is one extra request per open tab per minute.

**Hosting refinement (D15, 2026-12-11).** This supersedes the unconditional timing above, not the fallback itself: refresh every 5 minutes while SignalR is connected, every 60 seconds while disconnected/reconnecting or without SignalR, and immediately on reconnect. Board event refreshes wait a random 0–5 s; map event refreshes retain the 1 s debounce. Time-only changes can wait until the next 5-minute backstop plus up to 60 s of board output-cache lifetime. Board refreshes send the last strong rendered-content ETag; unchanged fragments return bodyless 304s without replacing the DOM. Connected tabs make 12 backstop requests/hour instead of 60.

## D4 Identity with admin-created accounts

**Context.** Only office reps and admins log in; students are anonymous. There is no public sign-up in the FSD.

**Decision.** ASP.NET Core Identity with `ApplicationUser : IdentityUser` plus `bool IsActive`, roles `Admin` and `OfficeRep`, and custom MVC account views (`/Account/Login`, `/Account/Logout`, `/Account/ChangePassword`, `/Account/AccessDenied`). An admin creates rep accounts, assigns `RepWindowAssignment` rows, and activates or deactivates them. A rep is verified iff they hold `OfficeRep` and `IsActive == true`; login refuses inactive users. The seed admin comes from user-secrets `Seed:AdminEmail` / `Seed:AdminPassword`; if either is missing, `DbSeeder` logs `Seed admin skipped: Seed:AdminEmail/Seed:AdminPassword not set` and continues.

**Consequence.** No email sending, no self-service password reset, no registration surface to abuse. Credentials are handed over out of band, and the admin is the only route to a new rep account.

## D5 Suspension auto-poll every 10 minutes plus add-only manual entry

**Context.** FR-007 requires an official suspension to appear within 15 minutes of publication. The FSD body says a 30-minute poll, which cannot meet that SLA. The PCO news page returned 403 during verification, so a source can fail at any time.

**Decision.** `SuspensionPollingService` is a `BackgroundService` with a `PeriodicTimer` of 10 minutes plus one run at startup, driven by the `Suspensions` config section. `SuspensionClassifier` decides whether an item is a suspension and which type and day it covers. Inserts are add-only: `/Admin/Suspensions/Create` (Admin only, `Origin=ManualEntry`) is the fallback and there is no edit or delete action anywhere. `ExternalId` (SHA-256 of the link, or of `SourceUrl` for manual rows) makes ingestion idempotent. A failing source logs `Suspension source {Name} failed: {status}` and the poll continues.

**Consequence.** Ingested suspensions take effect immediately, with no admin confirmation. Accepted risk: a classifier false positive blocks every window on the board as `Suspended (official)` until `EndsAtUtc`, because suspensions cannot be edited or deleted. The keyword lists in `Suspensions:Keywords` are therefore the main mitigation and must be reviewed whenever a false positive is reported. Only PUP is polled; DepEd and Malacañang announcements are entered manually.

**Source verification (issue #53, 2026-12-06 ~05:18 UTC).** A once-only check using the configured named HTTP client and real fetcher + parser returned:

| Source | HTTP / content type | UTF-8 BOM | Result |
|---|---|---|---|
| PUP | 200 / `text/html` | Yes | 10 parsed items |
| DepEd | 200 / `application/rss+xml; charset=UTF-8` | No | 10 parsed items |
| PCO | 403 / `text/html; charset=UTF-8` | No | Fetch rejected before parsing |

A normal Edge visit also returned 403 with an access challenge instead of the article list. No access workarounds were attempted. The PCO URL and `article h2 a` selector are unchanged; the selector remains unconfirmed. Before re-enabling PCO, check the selector on the actual article list and confirm the configured client can fetch and parse it.

**Isolated local fallback verification.** With PCO disabled, an authenticated admin submitted a manual entry. The open public window changed from `Open` to `Suspended (official)` with the banner, without reload, in 2.34 seconds; four of four windows were suspended.

**Owner decision (2026-12-06).** Poll only the PUP feed. DepEd was removed because it is a national/basic-ed feed, not PUP-specific; PCO was removed because it returned 403 with an access challenge and its selector could not be verified. DepEd and Malacañang announcements are entered manually at `/Admin/Suspensions/Create`. The `SuspensionSource` enum values (`Pup`, `DepEd`, `Malacanang`) are kept for stored rows and manual entry.

## D6 Leaflet with OpenStreetMap tiles

**Context.** FR-016 to FR-019 need a campus map with one pin per office, state colouring, and an admin drag-to-place tool.

**Decision.** Leaflet 1.9.4 from `wwwroot/lib/leaflet/`, OpenStreetMap Standard tiles at `https://tile.openstreetmap.org/{z}/{x}/{y}.png` with attribution `© OpenStreetMap contributors`. The CARTO Positron basemap was dropped on 2026-12-13 because it began returning 'API KEY REQUIRED' watermarked tiles without a key. The initial view fits the whole Main Campus, bounds `[[14.5959, 121.0040], [14.5999, 121.0130]]` (the OpenStreetMap campus outline plus the west compound), so Leaflet picks the zoom that fits the screen. Pin colour comes from `worstState` resolved server-side in `GET /Map/Pins`.

**Consequence.** No API key and no vendor account. The tile usage policy is fine for a campus-scale pilot but not for heavy traffic, so a tile provider review is part of any hosting decision (see D2). The seeded coordinates are unverified until the admin pin tool is used.

## D7 Asia/Manila service day, UTC storage, TimeProvider

**Context.** "Today" for a PUP student is a Manila calendar day, while servers and databases are best kept in UTC. The staleness rules and the 15-minute limits are time-sensitive.

**Decision.** Every timestamp is a UTC `DateTime` stored as `timestamptz` (D13). The service day is the Manila calendar date, stored as `DateOnly ServiceDate` (`date`) and computed when the row is written. `Services/ClockService.cs` exposes `DateOnly Today()` and `DateTime ToManila(DateTime utc)`; `TimeProvider` is injected everywhere and `DateTime.Now` is never called directly.

**Consequence.** No timezone arithmetic at read time and no locale-dependent behaviour. Tests can move the clock with `FakeTimeProvider`, which is the only way the threshold and "yesterday" cases are testable.

## D8 Anonymous device identity via `ic_did` and a salted hash

**Context.** Queue reports and confirmations need anonymous first-use and per-device limits (FR-009, FR-011), and NFR privacy rules forbid storing IP addresses.

**Decision.** `DeviceIdMiddleware` sets the cookie `ic_did` (random GUID, HttpOnly, SameSite=Lax, 365 days) when absent, and stores the value in `HttpContext.Items["ic_did"]`. What lands in the database is `DeviceHash`: hex SHA-256 of the cookie value plus the user-secret `Device:Salt` (Development falls back to `dev-salt` with a warning). The first report per device per Manila service day is anonymous; further reports that day require Google sign-in, with one report per signed-in account per window per 5 minutes (D17). Confirmations remain limited to one per window per device per service day. The `public-post` rate limit remains 30 POSTs per minute per device on anonymous POST actions.

**Consequence.** First reports remain anonymous and no names or emails are stored; anonymous device limits can be reset by clearing the cookie. Losing the salt makes historical hashes unusable, so it is treated as a long-lived secret.

## D9 Both class and work suspensions override office states

**Context.** BR-01 and FR-008 say an official suspension overrides window status, but the FSD does not split class from work suspensions.

**Decision.** Any active `Suspension`, whatever its `Type` (`Classes`, `Work`, `ClassesAndWork`) and `SourceKind`, overrides the resolved window state: rule 1 of `StatusResolver` returns `Suspended (official)` with source `Official suspension`. The office state, note and cut-off badge are hidden while it is active.

**Consequence.** The conservative reading keeps students from commuting into a suspended campus. Contingency: if the team decides only work suspensions should close windows, rule 1 becomes `Type is Work or ClassesAndWork`, and this decision and the FSD amendment note are updated together.

## D10 Unconfirmed hides the old state

**Context.** FR-006 requires a state older than the staleness threshold (default 240 minutes) or from a previous service day to be treated as unknown for today.

**Decision.** Rules 3 and 4 of `StatusResolver` return `DisplayState = Unconfirmed` with the label `Unconfirmed today`. Rule 3 adds the secondary text `Last official post {age} ago`; rule 4 adds `No official post yet`. The stale `Open`/`Limited`/`Closed` value is never displayed.

**Consequence.** Students see what is true today, not a comfortable but outdated answer. The trade-off is a greyer board in the morning before reps post; the age text and the student report block carry the information instead.

## D11 Reliability indicator: 30 days, minimum 5 confirmations

**Context.** FR-012 asks for a per-office reliability indicator, and F-006 stores confirmations per window. Showing a percentage from three taps would mislead.

**Decision.** `ReliabilityService` aggregates the office's window confirmations over the last 30 service days. At 5 or more it shows `{pct}% matched · {total} confirmations, last 30 days` with the percentage rounded to a whole number; below 5 it shows `Not enough confirmations yet`. It is recomputed on every request with no caching.

**Consequence.** Confirmations are stored per window and aggregated per office, which resolves the FSD wording conflict. Early in a pilot every office shows the "not enough" text, which is the honest result. One query per office per board render is acceptable at campus scale.

## D12 LibMan for client libraries, not npm

**Context.** The front end uses Bootstrap 5, jQuery with jQuery validation (from the MVC template), Leaflet and the SignalR browser client.

**Decision.** Client libraries are restored with LibMan from the `jsdelivr` provider. `libman.json` pins `bootstrap@5.3.3`, `jquery@3.7.1`, `jquery-validation@1.21.0`, `jquery-validation-unobtrusive@4.0.0`, `leaflet@1.9.4` (`dist/leaflet.js`, `dist/leaflet.css`, `dist/images/*` → `wwwroot/lib/leaflet/`) and `@microsoft/signalr` (`dist/browser/signalr.min.js` → `wwwroot/lib/signalr/`), each restoring only the files the views load. Teammates run `libman restore`; `wwwroot/lib/` is restored output and is added to `.gitignore` during M0.

**Consequence.** No Node toolchain and no lockfile drift. A library upgrade is a version bump in `libman.json` plus a restore. No vendor file is committed.

Rejected: npm install of any client package (adds a Node toolchain and a second lockfile to a .NET-only repo).

## D13 Database on PostgreSQL (Neon)

**Context.** Production needs a free-tier database on Neon. Local development and CI must use the same engine as production. This supersedes D2.

**Decision.** PostgreSQL 17 locally and in CI (`postgres` service container), and Neon PostgreSQL in production. Start the local database with:

```powershell
docker run -d --name iskocheck-pg -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:17
```

**Consequence.** Use the Npgsql EF Core provider. Office and window names use `citext` for case-insensitive uniqueness; timestamps use `timestamptz` (UTC). Data Protection keys persist in the Postgres table `DataProtectionKeys` across app restarts. Migrations are regenerated from scratch as a single `InitialCreate`.

## D14 Free-tier hosting on Railway and Neon

**Superseded** by D15 for hosting.

**Context.** M0–M7 are merged into `main`; deployment starts now. This supersedes D2's "no hosting" consequence.

**Decision.** One Railway service runs the ASP.NET Core app from the repository's Dockerfile, backed by one Neon database. Railway auto-deploys from `main` after CI `build-test` passes.

**Consequence.** Railway's `preDeployCommand` runs an EF migrations bundle before rollout; production migrations do not run at app startup. Production infrastructure and secrets are configured once by the user; see [deployment §7](deployment.md#7-user-setup-for-production-run-once). No deploy secrets are stored in GitHub.

## D15 Free-tier hosting on Render behind a Vercel rewrite

**Superseded** by D16 for the published entry URL.

**Context.** Railway's free plan credit is too small ([deployment §2](deployment.md#2-free-limits-against-the-worst-case)). Hosting must cost $0 and keep the public URL `https://iskocheck.vercel.app`; Vercel cannot run .NET. This supersedes D14's Railway hosting; Neon is unchanged.

**Decision.** One Render free Docker web service, configured by `render.yaml`, auto-deploys from `main` only after GitHub checks (CI `build-test`) pass. The Vercel Hobby project in `vercel/` rewrites every path to Render.

**Consequence.** Migrations run in the container entrypoint because Render Free has no pre-deploy command; failure aborts startup. App redirects are relative to retain the public host. SignalR uses long polling only on `*.vercel.app`, where WebSockets do not pass the rewrite; elsewhere it allows WebSockets | LongPolling. The 80 s timeout applies to every long poll on all hosts; the refresh backstop remains, every 5 minutes while connected and every 60 seconds otherwise. Board conditional refreshes return 304 when the rendered-content ETag is unchanged; changed-board broadcasts still transfer the full fragment. Vercel Hobby's 1M monthly CDN-request cap does not fit the agreed worst case: a write storm exhausts it within an hour. `https://iskocheck.onrender.com` is the fallback; a paused Hobby team must wait at least 30 days and request manual restoration. Render sleeps after 15 min idle, with a roughly one-minute cold start.

Rejected: Railway Free ($1 monthly credit is insufficient), Vercel redirect (exposes the onrender URL).

## D16 Published links and QR codes point to Render, not the Vercel proxy

**Context.** Vercel Hobby allows 1M CDN requests/month, which the agreed worst-case write storm exhausts within an hour ([deployment §2](deployment.md#2-free-limits-against-the-worst-case)). A pause hits the whole account, including its other projects, for at least 30 days and requires manual restoration. This supersedes D15's fallback-only use of the Render URL.

**Decision.** Printed QR codes and every published/permanent link (student council page, GitHub Pages status page, social posts, README) use exactly `https://iskocheck.onrender.com/`; `iskocheck.vercel.app` is only for informal sharing. Print assets are in `docs/assets/qr/`; regeneration is documented in [deployment §4](deployment.md#qr-codes).

**Consequence.** Published-link and QR-originated storm traffic bypasses Vercel and stays within Render/Neon free limits, subject to the cache and pre-launch [load verification](deployment.md#6-load-test-before-launch). Cookies are host-scoped, so the two hosts keep separate device ids and staff logins. If the Render service name changes, update every published link and regenerate and reprint the QR codes.

Rejected: vercel.app on QR codes with a pre-storm fallback announcement (a late announcement takes down every project in the account), Vercel Pro (cost), separate Vercel account (still caps IskoCheck).

## D17 Optional Google sign-in for repeat queue reports and Turnstile (2026-12-13)

**Context.** Anonymous queue reports need a practical human check and a way to reduce repeat submissions without collecting student identity details. Full Cloudflare Bot Management is not available for the Render deployment: the `onrender.com` host cannot be proxied through Cloudflare without an owned domain.

**Decision.** A device's first queue report per Manila service day remains anonymous. Further reports that day require optional Google sign-in; signed-in accounts are limited to one report per window per 5 minutes. The `ic_student` cookie (scheme `Student`) contains exactly one claim, `student`, a hex SHA-256 of `google:` + the Google subject + `Device:Salt`; no name or email is stored. Turnstile runs on every queue report and is verified server-side. Its configuration is mandatory in Production; Development and Testing use Cloudflare's always-pass test keys. OAuth requests only `openid`, uses callback `/signin-google`, and accepts local return URLs only.

**Consequence.** Repeat-report controls gain an account-scoped limit while retaining anonymous first use and storing no name or email. Turnstile provides a human check without requiring a proxied custom domain. Sign-in through `iskocheck.vercel.app` may not complete because Google's registered callback targets the Render host.
## FSD discrepancies

The following conflicts were found while writing these docs. Each is resolved as noted; the FSD document itself is not edited in this phase.

| # | Discrepancy | Resolution |
|---|---|---|
| 1 | The file name says `IskoCheck_FSD_v0.2.pdf`, but the document header reads Version 0.1 Draft. | Docs cite "FSD v0.2 (approved)". |
| 2 | Section 5 specifies a 30-minute suspension poll, but FR-007 requires appearance within 15 minutes. | Poll every 10 minutes (D5). |
| 3 | FR-012 describes reliability "per office", while F-006 stores confirmations "per window". | Store per window, aggregate per office over 30 days with a minimum of 5 (D11). |
| 4 | FR-008 and BR-01 let a suspension override office state without saying whether class and work suspensions behave the same. | Both override (D9). |
