# Deployment plan

Status: **In effect (D13, D14).** Production steps still to be performed by the user are in §7.

M0–M7 are merged into `main`; deployment starts now under these decisions in [decisions.md](decisions.md):

| Record | Supersedes | Change |
|---|---|---|
| D13 Database on PostgreSQL (Neon) | [D2](decisions.md#d2-sql-server-2025-local-first) | PostgreSQL 17 locally and in CI; Neon in production |
| D14 Free-tier hosting on Railway and Neon | the "no hosting" consequence of D2 and [architecture: deployment scope](architecture.md#deployment-scope) | One Railway service plus one Neon database, as below |

[D3](decisions.md#d3-signalr-with-a-60-second-refresh-fallback) (SignalR with a 60-second fallback poll) and [D4](decisions.md#d4-identity-with-admin-created-accounts) (ASP.NET Core Identity with admin-created accounts) **stay as they are**. Identity's tables move to PostgreSQL with D13.

Goal: run IskoCheck at **₱0** (BR-07, R-06), sized for the agreed worst case.

## Stack

| Layer | Where it runs | Free plan |
|---|---|---|
| Pages, static files, SignalR hub, suspension poller, staff login | One ASP.NET Core MVC app on **Railway** | Free |
| Database | **Neon** (PostgreSQL) | Free |

There is no separate frontend. The app renders every page from its Razor views and serves `wwwroot` (CSS, JS, images) itself, exactly as `dotnet run` does locally. Pages, cookies, POSTs and the SignalR connection all share one origin, so the `ic_did` device cookie, antiforgery tokens and the staff login cookie are first-party with no CORS or proxy setup.

```mermaid
flowchart LR
  P[Student or staff phone] -->|pages, wwwroot, POSTs, SignalR| R[Railway: ASP.NET Core MVC app]
  R -->|in-process output cache| R
  R -->|writes and cache misses| N[(Neon Postgres)]
  R -->|every 10 min| F[Official suspension feeds]
```

Free-plan limits were read from each vendor's own pages on 2026-12-05. Vendors change them often; re-check all of them before launch.

## 1. Worst case

Agreed: a **typhoon morning** with **5,000 visitors in one hour** and **1,500 users active at the same time**.

| Quantity | Derivation | Value |
|---|---|---|
| First page loads | 5,000 / 3,600 s × 3 burst factor | ~4/s |
| First-visit download | 1 page + Bootstrap, jQuery, SignalR, site CSS and JS, compressed | ~150 KB, ~0.75 GB per storm morning |
| Open board tabs and SignalR connections | agreed concurrency | 1,500 |
| 60 s fallback poll (D3) | 1,500 ÷ 60 s | 25 req/s |
| Refresh after one write (current code) | all tabs refetch `/Board/Cards` ~1 s after `windowUpdated` | 1,500 requests in ~2 s |
| Writes | reports, confirmations, decisions | 1–3/s at peak |

## 2. Free limits against the worst case

| Service | Free limit | Worst-case use | Verdict | At the limit |
|---|---|---|---|---|
| **Railway Free** | $5 of usage per month per the [Free plan page](https://docs.railway.com/pricing/free-plan) (some summaries quote $1; confirm); 1 project, 3 services, ≤1 vCPU and 0.5 GB RAM each; egress $0.05/GB from the same credit; sleeps after 5–10 min without outbound traffic; no custom domain | ~250 MB RAM ≈ $2.50/month if awake around the clock, less with overnight sleep; egress ~0.75 GB per storm morning ≈ $0.04 | Fits at $5; **does not fit at $1** | Service stops until the next billing cycle |
| **Neon Free** | 100 CU-hours, 1 GB storage, 5 GB egress per month; scales to zero after 5 min idle | Uncached, the 60 s poll keeps it awake all service hours: 0.25 CU × 16 h × 30 days ≈ **120 CU-hours, over the limit**. With the output cache (§3.2) it wakes only for writes and cache misses: ≈ 0.25 × 10 h × 22 days ≈ **55 CU-hours** | Fits **only with the cache** | Compute suspended until the next billing cycle |

## 3. Design

### 3.1 One Railway instance

Railway Free cannot scale out, so the app runs as one instance. These hold only with one instance; with two or more they would have to change:

| With one instance | With two or more |
|---|---|
| SignalR needs no backplane | A Redis/Valkey backplane or sticky sessions |
| In-memory `public-post` rate limiter is correct | Limit becomes 30 × N per device; move it to a shared store |
| In-process output cache is consistent | Cache eviction must be shared |
| One `SuspensionPollingService` | Single-runner lock, or rely on the `ExternalId` dedupe |

Other app settings:

- Data Protection keys persisted to Postgres, so a redeploy or restart invalidates neither antiforgery tokens nor staff login cookies.
- Forwarded headers configured, because Railway terminates HTTPS in front of the app.
- Migrations run as a release step (`dotnet ef migrations bundle`), never at startup.
- ReadyToRun build to keep memory and the monthly credit down; trimming is not used because EF Core, Razor and Identity are not trim-safe.
- Response compression and long `Cache-Control` on `wwwroot` files (already versioned with `asp-append-version`).

### 3.2 Board refresh and caching (D3 kept)

- ASP.NET Core output caching (in process) for `/Board/Cards`, the board page fragment and window cards, tagged per window and evicted on every write. The 60 s poll at 25 req/s and post-write refetches become cache hits that never reach Neon.
- Each refetch after `windowUpdated` or `suspensionChanged` waits a random 0–5 s instead of a fixed 1 s, spreading 1,500 requests over 5 s (~300 req/s, all cache hits).
- The backend coalesces broadcasts: at most one per window every 5 s.
- The suspension poller keeps the seen `ExternalId`s in memory after its first load, so it touches Neon only to insert a new suspension.

### 3.3 Database: Neon PostgreSQL (D13)

- Npgsql EF Core provider; regenerate migrations, including the Identity tables.
- Local development and CI use a `postgres:17` container; see [setup.md](setup.md) and the CI workflow.
- Unique office and window names use `citext` for case-insensitive comparisons.
- Timestamps use `timestamptz` (UTC), device hashes use `character(64)` and service days use `date`; see [data-model.md](data-model.md).
- Neon's pooled connection string with small EF pool sizes.

### 3.4 Railway sleeps when idle

Overnight, with no open connections, the service sleeps and the suspension poller (F-004, FR-007) stops. The first visitor wakes it with a cold start of a few seconds; the poller runs once at startup, so a suspension published overnight appears seconds after that first visit, pushed by `suspensionChanged`.

### 3.5 Map tiles

The campus map (F-007) uses OpenStreetMap tiles ([D6](decisions.md#d6-leaflet-with-openstreetmap-tiles)). At 1,500 concurrent users the map is a small share of traffic, but the OSM tile usage policy forbids heavy use; if map views grow, switch to a free-tier tile provider with an API key.

## 4. When a quota runs out

With one host there is nothing in front of Railway to show a fallback page. Instead:

- A static status page on **GitHub Pages** ("IskoCheck is over capacity or down. Check official PUP channels for suspensions."), linked from the QR tarpaulins, the student council page and the app footer.
- Usage alerts at 70% of the Railway credit and Neon CU-hours go to the team, who post on the status page.

## 5. Release runbook

Railway deploys automatically from `main` after CI `build-test` passes; no deploy secrets are stored in GitHub.

1. CI `build-test` green on `main`.
2. Railway builds the Dockerfile, which runs `dotnet publish -c Release` and `dotnet ef migrations bundle`.
3. Neon: branch production as the pre-release backup.
4. Railway's `preDeployCommand` runs the migrations bundle against production.
5. Deploy the app to Railway.
6. Smoke check: `/`, a window details page, staff sign-in at `/Account/Login`, a SignalR connection, a queue report POST.
7. Roll back: redeploy the previous Railway build; restore the Neon branch if a migration was destructive.

Secrets live only in Railway environment variables: the Neon connection string, `Device__Salt`, and `Seed__AdminEmail` / `Seed__AdminPassword` for the first production admin (a strong password, never the README demo one; removed after the first sign-in).

## 6. Load test before launch

k6, run from outside Railway, against a staging copy (a separate Neon branch and Railway environment) so production quotas are not spent. Script: 1,500 virtual users holding SignalR and polling every 60 s, 5,000 first loads over the hour, 3 writes/s. Pass: p95 under 1 s, no 5xx, a posted status visible in a second browser within 60 s, and measured Railway and Neon usage extrapolated to a month stays inside §2.

## 7. User setup for production (run once)

1. Authenticate to Neon and create the project:

   ```sh
   neonctl auth
   neonctl projects create --name iskocheck --region-id aws-ap-southeast-1
   ```

   The `iskocheck` project uses the free plan: project `solitary-firefly-16745827`, org `org-silent-thunder-68009723`.

   Copy the **pooled** connection string and convert it to Npgsql form:

   ```text
   Host=<pooler-host>;Database=neondb;Username=<u>;Password=<p>;SSL Mode=Require;Maximum Pool Size=5;Timeout=15;Command Timeout=30
   ```

2. Obtain the **direct (non-pooled)** connection string for migrations:

   ```sh
   neonctl connection-string --project-id solitary-firefly-16745827 --org-id org-silent-thunder-68009723 --database-name neondb --role-name neondb_owner
   ```

   Do not add `--pooled`. Convert it to Npgsql form for Railway variable `MIGRATIONS_CONNECTION`:

   ```text
   Host=<direct-host>;Database=neondb;Username=neondb_owner;Password=<p>;SSL Mode=Require;Channel Binding=Require
   ```

   Neon's pooler uses transaction-mode PgBouncer; use the direct connection for schema migrations. The migration was applied to Neon once over the direct connection; rerunning reported `No migrations were applied`.

3. Initialize Railway:

   ```sh
   railway init -n iskocheck
   ```

   In the Railway dashboard add a service from GitHub repo `Jimuelle07/IskoCheck`, branch `main`, enable **Wait for CI**, and generate a `*.up.railway.app` domain.

4. Set Railway variables:

   ```text
   ConnectionStrings__DefaultConnection=<pooled connection string from step 1, runtime only>
   MIGRATIONS_CONNECTION=<direct Npgsql connection string from step 2>
   Device__Salt=<generated salt>
   Seed__AdminEmail=<admin email>
   Seed__AdminPassword=<strong password, not the README demo one>
   ASPNETCORE_ENVIRONMENT=Production
   ```

   Generate `Device__Salt` with:

   ```sh
   openssl rand -hex 24
   ```

   Remove both `Seed__*` variables after the first admin sign-in.

5. Trigger or confirm the deploy; redeploy in Railway if the `main` merge happened before setup. Run the smoke check: `/` returns 200, a window details page returns 200, `/Account/Login` signs in with the seed admin, `/hubs/status` upgrades the WebSocket with 101, and a queue report POST redirects with a success flash.

6. Still open, not done by the implementation: GitHub Pages status page and 70% usage alerts (§4); k6 load test on staging (§6).
