# Deployment plan

Status: **plan only.** Nothing in this document is built, configured or deployed yet. The app stays local-first ([D2](decisions.md#d2-sql-server-2025-local-first)) while the remaining milestones are built. Deployment starts only after **every milestone in [roadmap.md](roadmap.md) (M0–M7) is complete**, and then the whole site is deployed at once, not feature by feature.

When that time comes, the plan proposes to supersede one existing decision and add one. Neither takes effect until a new decision record is merged into [decisions.md](decisions.md) **before** any code change:

| Proposed record | Supersedes | Change |
|---|---|---|
| D13 Database on PostgreSQL (Neon) | [D2](decisions.md#d2-sql-server-2025-local-first) | SQL Server 2025 → PostgreSQL, locally, in CI and in production |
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
- Trimmed, ReadyToRun build to keep memory and the monthly credit down.
- Response compression and long `Cache-Control` on `wwwroot` files (already versioned with `asp-append-version`).

### 3.2 Board refresh and caching (D3 kept)

- ASP.NET Core output caching (in process) for `/Board/Cards`, the board page fragment and window cards, tagged per window and evicted on every write. The 60 s poll at 25 req/s and post-write refetches become cache hits that never reach Neon.
- Each refetch after `windowUpdated` or `suspensionChanged` waits a random 0–5 s instead of a fixed 1 s, spreading 1,500 requests over 5 s (~300 req/s, all cache hits).
- The backend coalesces broadcasts: at most one per window every 5 s.
- The suspension poller keeps the seen `ExternalId`s in memory after its first load, so it touches Neon only to insert a new suspension.

### 3.3 Database: Neon PostgreSQL (D13)

- Npgsql EF Core provider; regenerate migrations, including the Identity tables.
- Local development and CI on a `postgres` container instead of SQL Server 2025; update [setup.md](setup.md) and the CI workflow.
- Postgres compares text **case-sensitively**: the unique office and window name indexes need `citext` or a case-insensitive collation to keep today's behaviour.
- Re-map `datetime2`, `char(64)` device hashes and `date` service days in [data-model.md](data-model.md).
- Neon's pooled connection string with small EF pool sizes.

### 3.4 Railway sleeps when idle

Overnight, with no open connections, the service sleeps and the suspension poller (F-004, FR-007) stops. The first visitor wakes it with a cold start of a few seconds; the poller runs once at startup, so a suspension published overnight appears seconds after that first visit, pushed by `suspensionChanged`.

### 3.5 Map tiles

The campus map (F-007) uses OpenStreetMap tiles ([D6](decisions.md#d6-leaflet-with-openstreetmap-tiles)). At 1,500 concurrent users the map is a small share of traffic, but the OSM tile usage policy forbids heavy use; if map views grow, switch to a free-tier tile provider with an API key.

## 4. When a quota runs out

With one host there is nothing in front of Railway to show a fallback page. Instead:

- A static status page on **GitHub Pages** ("IskoCheck is over capacity or down. Check official PUP channels for suspensions."), linked from the QR tarpaulins, the student council page and the app footer.
- Usage alerts at 70% of the Railway credit and Neon CU-hours go to the on-call person, who posts on the status page.

## 5. Release runbook

1. CI `build-test` green on `main`.
2. `dotnet publish -c Release` and `dotnet ef migrations bundle`.
3. Neon: branch production as the pre-release backup.
4. Run the migrations bundle against production.
5. Deploy the app to Railway.
6. Smoke check: `/`, a window details page, staff sign-in at `/Account/Login`, a SignalR connection, a queue report POST.
7. Roll back: redeploy the previous Railway build; restore the Neon branch if a migration was destructive.

Secrets live only in Railway environment variables: the Neon connection string, `Device__Salt`, and `Seed__AdminEmail` / `Seed__AdminPassword` for the first production admin (a strong password, never the README demo one; removed after the first sign-in).

## 6. Load test before launch

k6, run from outside Railway, against a staging copy (a separate Neon branch and Railway environment) so production quotas are not spent. Script: 1,500 virtual users holding SignalR and polling every 60 s, 5,000 first loads over the hour, 3 writes/s. Pass: p95 under 1 s, no 5xx, a posted status visible in a second browser within 60 s, and measured Railway and Neon usage extrapolated to a month stays inside §2.

## 7. Operations

On call: a rotating team member, named in the team channel each week. On a typhoon morning they watch the Railway and Neon usage dashboards and update the status page.

## 8. Considered and rejected

| Option | Why not |
|---|---|
| Vercel as frontend, CDN or proxy | Cannot run .NET, so it would only proxy the Razor app. Separate `*.vercel.app` and `*.up.railway.app` sites make the device cookie third-party; its Hobby plan pauses up to 30 days on overage and is limited to non-commercial use. Static files from Railway cost ~$0.04 per storm morning, so a CDN is not needed at this size. |
| Valkey cache (Aiven, Upstash or Railway) | Only needed with several instances. With one instance, the in-process output cache keeps Neon asleep just as well, with no extra service to run or lose. |
| Clerk for staff auth | The built-in ASP.NET Core Identity login (D4) already covers admins and office reps; no rewrite needed. |
| Azure SQL Database free offer (keep SQL Server) | ~28 vCore-hours a month; its 0.5 vCore minimum needs ~110 vCore-hours even with caching. |
| Azure App Service Free | 5 WebSockets per instance and 60 CPU minutes a day. |

## 9. Answers

| # | Question | Answer |
|---|---|---|
| Q1 | Where the frontend runs | In the same Railway app; no separate frontend host |
| Q2 | Database engine | PostgreSQL on Neon (proposed D13) |
| Q3 | Staff auth | Built-in ASP.NET Core Identity (D4 unchanged) |
| Q4 | Worst case | Typhoon morning: 5,000 visitors in an hour, 1,500 active at once |
| Q5 | When a quota runs out | Static status page on GitHub Pages, linked from QR codes and social posts |
| Q6 | Cache | In-process ASP.NET Core output cache; no Valkey |
| Q7 | On call | A rotating team member |
| Q8 | Railway sleeping overnight (poller paused until the first visit) | Open |
| Q9 | Railway Free credit: $5 or $1 a month | Open; confirm before launch |
