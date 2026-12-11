# Deployment plan

Status: **In effect (D13, D15, D16).** Production steps still to be performed by the user are in §7.

M0–M7 are merged into `main`; deployment starts now under these decisions in [decisions.md](decisions.md):

| Record | Supersedes | Change |
|---|---|---|
| D13 Database on PostgreSQL (Neon) | [D2](decisions.md#d2-sql-server-2025-local-first) | PostgreSQL 17 locally and in CI; Neon in production |
| [D15 Free-tier hosting on Render behind a Vercel rewrite](decisions.md#d15-free-tier-hosting-on-render-behind-a-vercel-rewrite) | D14's hosting decision | One Render service behind Vercel plus one Neon database, as below |
| [D16 Published links and QR codes point to Render, not the Vercel proxy](decisions.md#d16-published-links-and-qr-codes-point-to-render-not-the-vercel-proxy) | D15's published entry URL | Every published/permanent link and QR code goes directly to Render; Vercel stays for informal sharing only |

[D3](decisions.md#d3-signalr-with-a-60-second-refresh-fallback) keeps its fallback poll: every 5 minutes while SignalR is connected, every 60 seconds otherwise. [D4](decisions.md#d4-identity-with-admin-created-accounts) (ASP.NET Core Identity with admin-created accounts) stays unchanged. Identity's tables move to PostgreSQL with D13.

Goal: run IskoCheck at **₱0** (BR-07, R-06), sized for the agreed worst case. Open gap: casual vercel.app sharing can still exhaust Vercel Hobby (§2) and pause the whole account; every published link uses Render (§4) and the 70% CDN alert gives warning.

## Stack

| Layer | Where it runs | Free plan |
|---|---|---|
| Pages, static files, SignalR hub, suspension poller, staff login | One ASP.NET Core MVC app on a **Render free web service**, Docker, Singapore | Free |
| Published URL and printed QR destination | Phone → **Render** directly; `https://iskocheck.onrender.com/` | Free; bypasses Vercel's quota |
| Informal sharing URL and rewrite proxy | **Vercel** project in `vercel/`, rewriting every path to Render; `https://iskocheck.vercel.app` | Hobby |
| Database | **Neon** (PostgreSQL) | Free |

There is no separate frontend. The app renders every page from its Razor views and serves `wwwroot` (CSS, JS, images) itself, exactly as `dotnet run` does locally. Printed QR codes and every published/permanent link take phones directly to Render; informal Vercel links pass through the rewrite. On either path, pages, cookies, POSTs and SignalR share that path's origin, so the device cookie, antiforgery tokens and staff login cookie remain first-party; cookies do not carry between the two hosts.

Vercel external rewrites forward with the Render host. The app emits only relative redirects so navigation stays on `iskocheck.vercel.app`; `Program.cs` makes cookie login and access-denied redirects relative. WebSockets do not pass the rewrite and SSE is buffered, so SignalR uses long polling only on the `*.vercel.app` host; localhost and direct Render access allow WebSockets | LongPolling. The 80 s timeout applies to every long poll on all hosts, ending under the SignalR JS client's 100 s poll timeout and Vercel's 120 s proxied-request timeout. The refresh backstop runs every 5 minutes while connected, or every 60 seconds while disconnected/reconnecting or without SignalR.

```mermaid
flowchart LR
  P[Student or staff phone] -->|informal Vercel links: pages, wwwroot, POSTs, long polling| V[Vercel rewrite]
  P -->|published links and QR: pages, wwwroot, POSTs, WebSockets or long polling| R[Render: ASP.NET Core MVC app]
  V --> R[Render: ASP.NET Core MVC app]
  R -->|in-process output cache| R
  R -->|writes and cache misses| N[(Neon Postgres)]
  R -->|every 10 min| F[Official suspension feeds]
```

Vendors change free-plan limits often; re-check the linked plans before launch.

## 1. Worst case

Agreed: a **typhoon morning** with **5,000 visitors in one hour** and **1,500 users active at the same time**.

| Quantity | Derivation | Value |
|---|---|---|
| First page loads | 5,000 / 3,600 s × 3 burst factor | ~4/s |
| First-visit download | Office headers and assets only; window fragments load on demand | Re-measure with deployed assets and typical office usage |
| Open board tabs and SignalR connections | agreed concurrency | 1,500 |
| SignalR long polling when idle | 1,500 ÷ 80 s, excluding negotiation and reconnects | ~19 req/s, ~68k/h |
| Connected backstop refresh (D3) | 1,500 ÷ 300 s | 5 req/s, ~18k/h; disconnected tabs use 60 s (~90k/h at 1,500 tabs) |
| Requests per write broadcast | 1,500 poll restarts + up to 1,500 `/Board/Cards` header refetches, plus expanded offices' fragment revalidations; at most one broadcast per window per 5 s | Depends on offices expanded per tab |
| Writes | reports, confirmations, decisions | 1–3/s at peak |

First visits and `/Board/Cards` refreshes render **office headers only**, including window counts, per-state summaries and search metadata; all offices start collapsed. Window cards load on demand from `/Board/Office/{id}` when an office is expanded (up to four office requests at once). Refreshes revalidate the headers and expanded office fragments independently using ETags; unchanged fragments return **304 Not Modified**, with no body. The earlier full-board measurement (79 offices / 360 windows, ~900 KB raw) no longer describes the initial page or header refresh payload. Re-measure first-visit size and per-office transfer before launch; changed-broadcast traffic depends on which offices visitors expand.

## 2. Free limits against the worst case

| Service | Free limit | Worst-case use | Verdict | At the limit |
|---|---|---|---|---|
| **Render Free** | [750 instance-hours/month](https://render.com/docs/free), 512 MB RAM, 0.1 CPU; sleeps after 15 min without inbound traffic; ~1 min cold start | One always-on instance uses ≤744 h/month; long polling adds ~19 req/s before refreshes | Instance-hours fit; peak CPU/RAM require §6 | Free services suspend when the workspace exhausts its hours |
| **Vercel Hobby** | [Free, non-commercial use](https://vercel.com/docs/plans/hobby); [CDN Requests 1,000,000/month, Fast Origin Transfer 10 GB/month, Fast Data Transfer 100 GB/month](https://vercel.com/docs/limits) | Baseline excludes on-demand office requests: ≈186k requests/h before broadcasts (67.5k polls + 18k header refreshes + historical 100k first-load asset requests). Expanded offices add fragment loads and revalidations. Unchanged fragments are bodyless 304s but still count as requests; re-measure downloads before launch | **Informal sharing only; never published/permanent links or printed QR codes (D16).** Idle connected traffic alone fits only up to ~24 tabs open around the clock (~80 tabs over 10 h service days, 22 days/month), before first loads, office loads and broadcasts; **does not fit the agreed worst case**. Whether rewrites count toward Fast Origin Transfer is unconfirmed | The whole Hobby account pauses, including its other projects, for at least 30 days and [must be restored manually](https://vercel.com/kb/guide/why-is-my-account-deployment-blocked). Published links and printed QR codes already bypass Vercel via Render (§4); do not rely on a late fallback announcement |
| **Neon Free** | 100 CU-hours, 1 GB storage, 5 GB egress per month; scales to zero after 5 min idle | Uncached, disconnected tabs' 60 s polls keep it awake all service hours: 0.25 CU × 16 h × 30 days ≈ **120 CU-hours, over the limit**. With the output cache (§3.2) it wakes only for writes and cache misses: ≈ 0.25 × 10 h × 22 days ≈ **55 CU-hours** | Fits **only with the cache** | Compute suspended until the next billing cycle |

Rejected option: Railway Free's $1 monthly credit is too small for an app using ~250 MB RAM around the clock (~$2.50/month before egress).

## 3. Design

### 3.1 One Render instance

Render Free runs this app as one instance. These hold only with one instance; with two or more they would have to change:

| With one instance | With two or more |
|---|---|
| SignalR needs no backplane | A Redis/Valkey backplane or sticky sessions |
| In-memory `public-post` rate limiter is correct | Limit becomes 30 × N per device; move it to a shared store |
| In-process output cache is consistent | Cache eviction must be shared |
| One `SuspensionPollingService` | Single-runner lock, or rely on the `ExternalId` dedupe |

Other app settings:

- Data Protection keys persisted to Postgres, so a redeploy or restart invalidates neither antiforgery tokens nor staff login cookies.
- Forwarded headers configured, because Render terminates TLS in front of the app behind the Vercel rewrite.
- Migrations run at container start via `start.sh`: the EF bundle uses `MIGRATIONS_CONNECTION`. Render Free has no pre-deploy command, and every wake from sleep is a container start, so the bundle runs on each wake too (a no-op when up to date, adding a few seconds to the cold start). Failure aborts startup: Render keeps the previous deploy live only during deploys; a failure on wake leaves the service down until fixed.
- ReadyToRun build to reduce startup work; trimming is not used because EF Core, Razor and Identity are not trim-safe.
- Response compression and long `Cache-Control` on `wwwroot` files (already versioned with `asp-append-version`).

### 3.2 Board refresh and caching (D3 kept)

- ASP.NET Core output caching (in process) for `/Board/Cards` headers and `/Board/Office/{id}` window fragments, sharing a board tag evicted on every write, with a 60 s lifetime so time-based staleness is re-rendered after expiry. Each fragment gets a strong SHA-256 ETag; conditional cache hits return a bodyless 304 without reaching Neon. `Cache-Control: no-cache` requires revalidation. Backstop refreshes run every 5 minutes while SignalR is connected, every 60 seconds otherwise; reconnect refreshes immediately. Each refresh revalidates headers and expanded offices independently, leaving unchanged markup untouched.
- Each refetch after `windowUpdated` or `suspensionChanged` waits a random 0–5 s instead of a fixed 1 s, spreading 1,500 requests over 5 s (~300 req/s, all cache hits).
- The backend coalesces broadcasts: at most one per window every 5 s.
- The suspension poller keeps the seen `ExternalId`s in memory after its first load, so it touches Neon only to insert a new suspension.

### 3.3 Database: Neon PostgreSQL (D13)

- Npgsql EF Core provider; regenerate migrations, including the Identity tables.
- Local development and CI use a `postgres:17` container; see [setup.md](setup.md) and the CI workflow.
- Unique office and window names use `citext` for case-insensitive comparisons.
- Timestamps use `timestamptz` (UTC), device hashes use `character(64)` and service days use `date`; see [data-model.md](data-model.md).
- Neon's pooled connection string with small EF pool sizes.

### 3.4 Render sleeps when idle

Render sleeps after 15 min without inbound traffic. While asleep, the suspension poller (F-004, FR-007) stops. The first visitor wakes the service with a roughly one-minute cold start; the poller runs once at startup and pushes newly found suspensions through `suspensionChanged`. Active long-polling clients count as inbound traffic and keep the service awake.

### 3.5 Map tiles

The campus map (F-007) uses OpenStreetMap tiles ([D6](decisions.md#d6-leaflet-with-openstreetmap-tiles)). At 1,500 concurrent users the map is a small share of traffic, but the OSM tile usage policy forbids heavy use; if map views grow, switch to a free-tier tile provider with an API key.

## 4. When a quota runs out

Vercel forwards requests to Render; it does not provide an app fallback when Render or Neon is unavailable.

- A static status page on **GitHub Pages** ("IskoCheck is over capacity or down. Check official PUP channels for suspensions."), linked from printed materials, the student council page and the app footer. Every published/permanent link (status page, student council page, social posts, README) must point to **https://iskocheck.onrender.com/** as the published entry URL, matching the QR codes below, not only a pre-storm fallback. Direct access bypasses Vercel but cannot bypass a Render or Neon outage. Cookies are host-scoped: the device id and staff login on `iskocheck.vercel.app` do not carry over to `iskocheck.onrender.com`; users get a separate device id and staff must sign in again.
- Monitor Render instance-hours, Vercel CDN Requests and transfer, and Neon CU-hours; alerts at 70% go to the team, who post on the status page. Set a Vercel CDN Requests usage alert at 70% of the monthly 1,000,000 cap; it can fire within minutes of a write storm.
- After the pause, [request restoration from Vercel](https://vercel.com/kb/guide/why-is-my-account-deployment-blocked): the whole Hobby account must wait at least 30 days and does not resume on its own.

### QR codes

Printed QR codes on tarpaulins and posters and every published/permanent link (student council page, GitHub Pages status page, social posts, README) use exactly **https://iskocheck.onrender.com/** ([D16](decisions.md#d16-published-links-and-qr-codes-point-to-render-not-the-vercel-proxy)), so storm traffic bypasses the Vercel proxy and its quota from the start. **iskocheck.vercel.app is only for informal sharing**, never published/permanent links or printed QR codes.

Use [the SVG](assets/qr/iskocheck-onrender.svg) in `docs/assets/qr/` for large-format printing (black on white, including the quiet zone), or [the PNG](assets/qr/iskocheck-onrender.png) (1025 × 1025 px, 1-bit black on white). Both use error correction H and a four-module quiet border; preserve that border when laying out print materials. If the Render service name changes, regenerate and reprint before distributing, and update every published link (status page, student council page, social posts, README) to the new onrender host.

Regenerate from the repository root with Python `qrcode` and Pillow installed. Automatic sizing selects version 4 (33 × 33 modules); `box_size=25` gives a 1025 px PNG including the border:

```sh
python - <<'PY'
from pathlib import Path
import qrcode
from qrcode.image.svg import SvgPathFillImage

output = Path('docs/assets/qr')
output.mkdir(parents=True, exist_ok=True)
qr = qrcode.QRCode(error_correction=qrcode.constants.ERROR_CORRECT_H, box_size=25, border=4)
qr.add_data('https://iskocheck.onrender.com/')
qr.make(fit=True)
qr.make_image(image_factory=SvgPathFillImage).save(output / 'iskocheck-onrender.svg')
qr.make_image(fill_color='black', back_color='white').save(output / 'iskocheck-onrender.png')
PY
```

## 5. Release runbook

Render auto-deploys from `main` only after GitHub checks (CI `build-test`) pass; no deploy secrets are stored in GitHub.

1. Before pushing a release, branch Neon production as the pre-release backup.
2. Push the release to `main` and confirm CI `build-test` is green.
3. Render builds the Dockerfile, which runs `dotnet publish -c Release` and `dotnet ef migrations bundle`.
4. The container entrypoint runs the migrations bundle against production, then starts the app. It also runs on every wake from sleep (a no-op when up to date, adding a few seconds). Migration failure aborts startup; the previous deploy stays live only during deploys, while a failure on wake leaves the service down until fixed.
5. Confirm Render's `/healthz` returns `ok`.
6. Smoke check directly on the actual Render host (`https://iskocheck.onrender.com` unless §7 step 4 assigned another): `/` returns 200; `/hubs/status` connects via WebSockets (101) with long-polling fallback; staff sign-in at `/Account/Login` stays on the onrender host; a queue-report POST redirects with a success flash. Also smoke check the informal-sharing proxy through `https://iskocheck.vercel.app`: `/`, a window details page, staff sign-in at `/Account/Login` without leaving the Vercel host, `/hubs/status` long-polling requests returning 200, and a queue report POST with a success flash. On each host, a status posted in another browser must appear within 60 s.
7. Roll back: redeploy the previous Render deploy in the dashboard; restore the Neon branch if a migration was destructive. Check schema compatibility before rollback.
8. **Before launch and before each storm:** confirm `/healthz` on the actual Render host returns `ok`, every published link (status page, student council page, social posts, README) and the printed QR codes point to that Render URL, and the Vercel CDN Requests alert is set at 70%; an alert can fire within minutes of a write storm. If Vercel reaches its quota, post on the status page directing remaining vercel.app users to the Render URL.

Secrets live only in Render environment variables: the pooled Neon runtime connection string, direct migration connection string, `Device__Salt`, and `Seed__AdminEmail` / `Seed__AdminPassword` for the first production admin (a strong password, never the README demo one; removed after the first sign-in).

For proxy configuration changes, deploy the Vercel project from `vercel/` with `npx vercel --prod`.

## 6. Load test before launch

k6, run from outside Render/Vercel, against the **staging Render host directly** (a separate Neon branch and Render service). Script: 1,500 virtual users holding SignalR WebSockets with long-polling fallback, as QR users get, and conditionally refreshing every 5 minutes while connected (60 s when disconnected), 5,000 first loads over the hour, 3 writes/s. Pass: p95 under 1 s while awake, no 5xx, a posted status visible in a second browser within 60 s, and measured Render and Neon usage extrapolated to a month stays inside §2. Check unchanged refreshes return 304 and changed fragments return 200 with a new ETag; time-only staleness changes appear by the next connected backstop plus up to 60 s of output-cache lifetime. Measure the accepted cold start separately.

Keep any run through a staging Vercel project small: projects in the same Hobby account spend the same monthly 1M CDN-request cap, so staging does not isolate that quota. Use only a small proxy smoke check to verify long polling, relative redirects, cookies and POSTs; do not run the worst-case load through Vercel.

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

   Do not add `--pooled`. Convert it to Npgsql form for Render variable `MIGRATIONS_CONNECTION`:

   ```text
   Host=<direct-host>;Database=neondb;Username=neondb_owner;Password=<p>;SSL Mode=Require;Channel Binding=Require
   ```

   Neon's pooler uses transaction-mode PgBouncer; use the direct connection for schema migrations. The migration was applied to Neon once over the direct connection; rerunning reported `No migrations were applied`.

3. In the Render dashboard, choose **New → Blueprint**, connect repo `Jimuelle07/IskoCheck`, and use the root `render.yaml`. Fill the `sync: false` environment variables:

   ```text
   ConnectionStrings__DefaultConnection=<pooled Npgsql connection string from step 1>
   MIGRATIONS_CONNECTION=<direct Npgsql connection string from step 2>
   Device__Salt=<generated salt>
   Seed__AdminEmail=<admin email>
   Seed__AdminPassword=<strong password, not the README demo one>
   ```

   The blueprint sets `ASPNETCORE_ENVIRONMENT=Production`. Generate `Device__Salt` with:

   ```sh
   openssl rand -hex 24
   ```

4. Wait for `https://iskocheck.onrender.com/healthz` to return `ok`. If the service name is taken, Render assigns `iskocheck-xxxx.onrender.com`; put that exact host in the rewrite destination in `vercel/vercel.json`, regenerate both QR codes with the new host using §4's snippet, and update every published link (status page, student council page, social posts, README) to the new onrender host before the next step. Update the printed URL and reprint any existing materials before distributing.

5. Link and deploy the Vercel project:

   ```sh
   cd vercel && npx vercel link
   npx vercel --prod
   ```

   Choose project name `iskocheck` and confirm `iskocheck.vercel.app` in project domain settings. If unavailable, use the assigned `*.vercel.app` URL and report it to the team; do not claim the requested domain is configured.

6. Smoke check directly on the actual Render host (`https://iskocheck.onrender.com` unless §7 step 4 assigned another): `/` returns 200; `/hubs/status` connects via WebSockets (101) with long-polling fallback; `/Account/Login` signs in with the seed admin and lands on `/Admin/Offices` on the onrender host; a queue-report POST redirects with a success flash. Also smoke check the informal-sharing proxy at `https://iskocheck.vercel.app`: `/` and a window details page return 200; `/Account/Login` signs in with the seed admin and lands on `/Admin/Offices` on the Vercel host; `/hubs/status` long-polling requests return 200 in browser devtools; a queue report POST redirects with a success flash. On each host, post a status in another browser and confirm it appears within 60 s. Then remove both `Seed__*` variables from Render.

   If the rewrite breaks POSTs or cookies, replace `vercel/vercel.json` with a non-permanent redirect to the actual Render URL and redeploy Vercel; tell users that this fallback exposes the Render host:

   ```json
   {
     "$schema": "https://openapi.vercel.sh/vercel.json",
     "framework": null,
     "buildCommand": "",
     "outputDirectory": "public",
     "redirects": [{ "source": "/(.*)", "destination": "https://iskocheck.onrender.com/$1", "permanent": false }]
   }
   ```

7. Still open, not done by the implementation: print and distribute the QR codes from `docs/assets/qr/` pointing to **https://iskocheck.onrender.com/**; publish that URL on the GitHub Pages status page, student council page, social posts and README, and use it for every published/permanent link; set 70% usage alerts including Vercel CDN Requests (§4); run the k6 load test on staging (§6).
