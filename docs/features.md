# Features

This document describes every IskoCheck feature in build terms: what it does, which user stories and functional requirements it satisfies, which routes, controllers and views implement it, the rules and edge cases that decide behaviour, and the exact UI strings it renders. It is derived from FSD v0.2 (approved).

Feature scope (FSD section 5): F-001 office status posting, F-002 public status board, F-003 stale-status handling, F-004 official suspension override, F-005 student queue reports, F-006 "Was it right?" confirmations, F-007 campus map, plus the three built-in rules (FR-013 no personal names, FR-014 no payments, FR-015 usage counting). Requirements use the FSD IDs FR-001…FR-019 and business rules BR-01…BR-07; architecture and folder names are in [architecture.md](architecture.md), entities in [data-model.md](data-model.md), test names in [testing.md](testing.md), build order in [roadmap.md](roadmap.md).

| Feature | Scope | Routes | FRs |
|---|---|---|---|
| F-001 | Office status posting | `/Rep`, `POST /Rep/Status/Post`, `/Admin/Status` (authenticated) | FR-001, FR-002, FR-003 |
| F-002 | Public status board | `/`, `/Board/Cards`, `/Board/Office/{id}` | FR-004, FR-005 |
| F-003 | Stale-status handling | none (rendering rule) | FR-006 |
| F-004 | Official suspension override | `/Admin/Suspensions`, `/Admin/Suspensions/Create` (authenticated) | FR-007, FR-008 |
| F-005 | Student queue reports | `/Window/{id}`, `POST /Window/{id}/QueueReport` | FR-009, FR-010 |
| F-006 | "Was it right?" confirmations | `POST /Window/{id}/Confirmation` | FR-011, FR-012 |
| F-007 | Campus map | `/Map`, `/Map/Pins`, `/Admin/Offices/{id}/Pin` (authenticated) | FR-016, FR-017, FR-018, FR-019 |

The UI is built with ASP.NET Core MVC controllers + Razor views; there is no client-side rendering framework.

## F-001 Office status posting

**What it does.** A verified office representative opens `/Rep`, sees only the windows assigned to them, picks Open, Limited or Closed, optionally adds a short note and the queue cut-off flag, and submits once. The status is appended and broadcast to every open board and map.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-02 | As an office representative, I want to set my window’s state in one action from my phone, so that posting fits into a busy shift. |
| US-03 | As an office representative, I want to flag that the queue cut-off has been reached, so that students stop travelling for a window that will not serve them. |

### Requirements covered

- **FR-001** — set the current day’s state of an assigned window to Open, Limited or Closed in a single submit from a mobile browser. *Acceptance:* given a verified representative on a phone, when they choose a state and submit once, the new state appears on the public view with no further steps.
- **FR-002** — attach an optional short note and a "queue cut-off reached" flag to a status. *Acceptance:* given a status with a note and the cut-off flag, the public view shows both on that window.
- **FR-003** — restrict posting to verified representatives and to their assigned windows. *Acceptance:* an unverified user, or a representative posting to an unassigned window, is refused and no status is saved.

### Routes, controllers and views

| Route | Controller.Action | Access |
|---|---|---|
| `GET /Rep` | `Rep/StatusController.Index` | `OfficeRep` + `IsActive` |
| `POST /Rep/Status/Post` | `Rep/StatusController.Post` | `OfficeRep` + `IsActive` + assignment check |

`Index` lists the signed-in rep’s assigned windows from `RepWindowAssignment`, each with one form: state radios, note input (max 140 characters), cut-off checkbox, Submit. Views live under `Areas/Rep/Views/Status/`. The form posts to `Post`, which appends one `OfficeStatus` row:

- `ServiceWindowId` from the form, validated against `RepWindowAssignment` for the current user.
- `State` = `Open` / `Limited` / `Closed`.
- `Note` = trimmed input, or `null` when blank.
- `CutoffReached` = checkbox value.
- `PostedAtUtc` = `TimeProvider.GetUtcNow()`; `ServiceDate` = `ClockService.Today()` (Asia/Manila calendar date).
- `PostedByUserId` = current user id (internal audit only).
- `RoleLabelSnapshot` = `ServiceWindow.RoleLabel` at post time.

After saving through `StatusPostingService`, the server requests a coalesced `windowUpdated(int serviceWindowId)` broadcast on `/hubs/status` and redirects back to `GET /Rep` with a success state.

### Rules and edge cases

- **Authorisation is server-side, not just hidden UI.** The POST re-checks role `OfficeRep`, `ApplicationUser.IsActive`, and the `(UserId, ServiceWindowId)` assignment. Any failure returns 403 and saves nothing. The admin deactivation path takes effect on the next request because `IsActive` is checked per request.
- **Append-only.** A post is never edited or updated; a rep who changes their mind submits again, creating a new `OfficeStatus` row. The newest row per window drives the board (see [F-003](#f-003-stale-status-handling)).
- **Role label is snapshotted.** Renaming a window’s `RoleLabel` later does not rewrite history; old rows keep the label that was shown when posted.
- **No identity leaks.** `PostedByUserId` never leaves the database layer; the public board only shows `RoleLabelSnapshot` (FR-013).
- **No payment fields.** The form has state, note and cut-off only (FR-014).
- Every POST carries `[ValidateAntiForgeryToken]`; the app-wide rate limiter does not apply to authenticated rep posts, only anonymous posts use policy `public-post`.
- The note is plain text, rendered with normal Razor encoding. It is not interpreted as HTML or Markdown.

### Admin status updates

`/Admin/Status` is the admin landing page after sign-in and the first admin navigation item, **Update status**. It lists active offices with search and state summaries. Selecting an office opens its active windows; an admin can apply Open, Limited or Closed, an optional note (up to 140 characters) and the queue cut-off flag to all of them in one submit, or override one window.

| Route | Controller.Action | Access |
|---|---|---|
| `GET /Admin/Status` | `Admin/StatusController.Index` | Active `Admin` |
| `GET /Admin/Status/{officeId}` | `Admin/StatusController.Office` | Active `Admin` |
| `POST /Admin/Status/{officeId}/All` | `Admin/StatusController.All` | Active `Admin`, antiforgery |
| `POST /Admin/Status/{officeId}/Window` | `Admin/StatusController.Window` | Active `Admin`, antiforgery |

Both rep and admin posting use `Services/StatusPostingService.cs`: append the status rows in one save, then broadcast `windowUpdated` for one window or one `boardChanged` for several. Admin posts snapshot the role label `Admin`, never a personal name. Admin posting does not require a rep assignment; rep posting still does. Inactive admins, inactive offices/windows and a window belonging to another office cannot be posted to. Invalid input saves nothing; an office with no active windows shows `This office has no active windows to update.`

#### Demo data

`GET /Admin/Demo` (`Admin/DemoController`, active `Admin`) exists only when `Demo__Enabled=true`; otherwise every `/Admin/Demo` route returns 404 and no nav link shows. **Randomize statuses** (`POST /Admin/Demo/Randomize`, antiforgery) replaces earlier demo rows; about 8% of eligible windows (at least one when there are five or more) stay Unconfirmed, with half having no demo post and half retaining a yesterday-dated post. Remaining windows receive fresh statuses (about 65% Open, 25% Limited, 10% Closed), sample notes and cut-off flags, plus 1 to 4 queue reports on most Open and Limited windows and 6 to 24 "Was it right?" confirmations per office over the last 30 days. Fresh posts are labelled `Demo data`; while any demo statuses exist, `Services/DemoRefreshService.cs` re-randomizes them at startup and every `Demo__RefreshMinutes` (default 120), as the admin who started the demo. **Typhoon simulation** (`POST /Admin/Demo/Typhoon`) creates a one-hour demo suspension that shows the official-suspension banner and Suspended (official) status to everyone and hides student queue reports on cards, window pages and map pins while it runs (real suspensions keep showing them); **End simulation** (`POST /Admin/Demo/TyphoonEnd`) ends it. **Remove demo data** (`POST /Admin/Demo/Clear`) deletes demo posts, reports, confirmations and demo suspensions. Real posts, reports and suspensions are never modified.

### UI strings

| Context | String |
|---|---|
| State radio labels | `Open`, `Limited`, `Closed` |
| Cut-off checkbox label | `Queue cut-off reached` |
| Board/detail badge when `CutoffReached` is true | `Queue cut-off reached` |
| Public source label for a fresh official post | `Official office · {RoleLabelSnapshot}` (seeded labels: `Registrar window rep`, `Cashier window rep`) |

## F-002 Public status board

**What it does.** Any visitor with no account opens `/` and sees every active office, collapsed by default. Each office header shows its building (when set), active-window count and per-state counts. Expanding an office loads its window cards with the current displayed state, note, cut-off badge, source label and age, and shows a bottom-right notification with the office hours (the office's own, or the Settings default `{ServiceDays}, {start}–{end}`, initially `Tue–Sat, 8:00 AM–5:00 PM`) and a Monday–Sunday strip (open days green, closed days red, today marked in Manila time); the header shows `Open now`, `Opens {time}`, `Closed now` or `Closed today` from the current Manila time and updates while the notification is open; it pops in, shows a countdown bar that fills over 6 seconds, and pops out when the bar is full; hovering or focusing it pauses the countdown, which resumes with the time left. Opening another office replaces it at once. Opening an office on the campus map shows the same notification. An active official suspension is pinned above the offices.

**Language.** The public pages, the staff Account pages (log in, change password, log out, access denied) and the Admin and Rep areas are available in English and Tagalog (`fil`). Besides the language switch (`POST /Language/Set`), the indexable Tagalog URLs `/tl` (or `/tl/`), `/tl/Map`, `/tl/Privacy`, `/tl/Office/{id}` and `/tl/Window/{id}` render the matching page in Tagalog with its own canonical URL and `hreflang` links, and set the culture cookie so later pages stay in Tagalog. Any other `/tl` path returns 404.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-01 | As a commuting student, I want to see whether the window I need is open, limited, or closed today, so that I don’t spend half a day on a wasted trip. |

### Requirements covered

- **FR-004** — make every active office and window available without login, with each window’s current state, note, cut-off flag and time since last update. *Acceptance:* opening the public URL shows all active office headers; expanding an office shows its active windows.
- **FR-005** — label every displayed entry with its source (Official office, Student-reported, or Official suspension) and its age. *Acceptance:* no entry on the public view lacks a source label and an age. (BR-03.)

### Routes, controllers and views

| Route | Controller.Action | Access | Purpose |
|---|---|---|---|
| `GET /` | `BoardController.Index` (default route) | Public | Full board page; logs `UsageEvent` type `BoardViewed` |
| `GET /Board/Cards` | `BoardController.Cards` | Public | `_Cards`: suspension banner and office headers only |
| `GET /Board/Office/{id}` | `BoardController.Office` | Public | `_OfficeWindows`: lazy-loaded cards for one active office |

The board uses `WindowStatusLoader` and the shared `StatusResolver` for current states, reports, confirmations and the active suspension. Offices and windows are ordered by `SortOrder`. Views: `Views/Board/Index.cshtml`, `_Cards.cshtml` and `_OfficeWindows.cshtml`. `wwwroot/js/board.js` manages disclosures, search and return position; `status-refresh.js` manages hub-triggered refresh.

Both fragment routes use output-cache policy `board`; writes evict its tag. Strong content-hash ETags support `If-None-Match` and return **304 without a body** for unchanged content, including cache misses handled by scoped middleware. Clients send the validator explicitly and skip redraw on 304.

### Rules and edge cases

- **Every entry is sourced and aged.** Cards render official information separately from recent student reports, each with source and age; empty queues use one compact line. This is FR-005 and BR-03.
- **The resolver is shared.** Board, window details and map all call the same `StatusResolver`; the algorithm is specified once in [F-003](#f-003-stale-status-handling) and referenced here rather than duplicated.
- **Inactive entities are hidden.** Offices with `IsActive=false` and windows with `IsActive=false` are excluded; history rows for them remain.
- **Suspension banner.** When a suspension is active, `BoardController` renders it above the cards container: `Official suspension · {SourceKind}` with the suspension title, age measured from `PublishedAtUtc`, and a link to `SourceUrl` (see [F-004](#f-004-official-suspension-override)). It shows a countdown bar that fills over 12 seconds; hovering or focusing it pauses the countdown, which resumes with the time left, and live refreshes keep the bar where it was. When the bar is full, or the visitor dismisses it, it fades out and stays hidden for that browser session until a different suspension is posted.
- **Live refresh.** `windowUpdated(int serviceWindowId)`, `suspensionChanged()` and `boardChanged()` trigger a debounced (1 s) refresh of office headers and expanded offices. Reconnect triggers catch-up. The backstop runs every **5 minutes while SignalR is connected**, or **60 seconds otherwise**, covering staleness changes that produce no event.
- **Reachable controls without loading cards.** A sticky search bar offers tolerant, task-aware search, task/status chips, office jump and expand/collapse controls. Search and task chips match header `data-search` containing window names/descriptions; status chips match `data-states`. Collapsed offices need no card request to filter. Expand-all loads at most four offices concurrently. Desktop sidebar search focuses this same bar; other pages keep their search form.
- **Readable on every device.** Compact phone cards, user-scaled text (at least 14px by default), and an expandable status legend explain official and student information without hover. Recent long or stopped queues add a disagreement summary.
- **Public window descriptions.** Board cards and window details omit phone-number and contact-line segments from imported descriptions; admin pages retain the raw text.
- **Desktop status explanations.** Hover or keyboard focus shows status meaning, freshness and student queue details; screen readers receive the status description directly. No tooltip on touch.
- **Keep your place.** Filters and expanded offices survive live refresh; deep links and returning from a window automatically expand the relevant office and restore position. A floating Top link helps with long boards.
- **Empty offices remain visible.** Active offices with no active windows show `No service windows listed yet.` when expanded.
- **Admin window status.** `/Admin/Windows` keeps management actions and Active/Inactive alongside **Office status** and **Student queue**, resolved from the same current data as the public board. Inactive windows or windows of inactive offices say **Not on public board**. The office filter applies to both initial rendering and the Admin-only `/Admin/Windows/BoardStatuses?officeId=…` refresh; live updates replace only status regions, preserving forms and focus. It uses the shared events, debounce, connection-aware backstop and reconnect catch-up. Failed or expired-session refreshes leave the current values intact; initial status also works without JavaScript.
- **Anonymous read access.** No login, personal data or write actions are required on the board.
- **View models carry no identity.** Public view models never contain `PostedByUserId`, user name or email (FR-013); notes and titles are Razor-encoded, never `Html.Raw`.
- **Suspension hides official state.** While a suspension is active the cards do not show the office state, note or cut-off flag; they show `Suspended (official)` instead (FR-008).

### UI strings

| Context | String |
|---|---|
| Fresh official post source | `Official office · {RoleLabelSnapshot}` |
| Student report source | `Student-reported` |
| Suspension source | `Official suspension` |
| Suspension banner | `Official suspension · {SourceKind}` |
| Stale or previous-day status | `Unconfirmed today` |
| Stale status secondary line | `Last official post {age} ago` |
| Previous-day post hint | `Waiting for the office’s first update today` |
| Stale same-day post hint | `Waiting for a fresh update from the office` |
| No official post yet | `No official post yet` |
| Cut-off badge | `Queue cut-off reached` |
| Suspended window label | `Suspended (official)` |

## F-003 Stale-status handling

**What it does.** An official post is only treated as today’s fact while it belongs to the current Manila service day and is younger than `SystemSettings.StalenessThresholdMinutes`. Otherwise the window renders `Unconfirmed today` and the old state value is suppressed.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-04 | As a student, I want old statuses to be marked “Unconfirmed today”, so that I don’t act on outdated information. |

### Requirements covered

- **FR-006** — display a status as "Unconfirmed today", not as current fact, when it was not posted in the current service day or is older than the configured staleness threshold. *Acceptance:* given a threshold of 4 hours, a status posted 5 hours ago shows "Unconfirmed today"; a status from a previous day never shows as today’s state. (BR-05.)

### Status resolution algorithm

`Services/StatusResolver.cs` exposes one method, called by the board, `GET /Window/{id}` and `GET /Map/Pins`:

```
WindowStatusView Resolve(ServiceWindow w, OfficeStatus? latest, Suspension? active,
                         QueueReport? latestReport, int reportsToday,
                         DateTime nowUtc, SystemSettings s)
```

Rules are applied in this order; the first match wins:

1. **Active suspension.** If `active` is non-null (`StartsAtUtc <= now < EndsAtUtc`, any `Type`), then `DisplayState = Suspended`, label `Suspended (official)`, source `Official suspension`, age measured from `PublishedAtUtc`, link to `SourceUrl`. The office state, note and cut-off flag are hidden (FR-008, BR-01, D9).
2. **Fresh official post.** If `latest.ServiceDate == Today()` and `now - latest.PostedAtUtc <= StalenessThresholdMinutes`:
   - `DisplayState` = `latest.State` (`Open` / `Limited` / `Closed`).
   - Source = `Official office · {RoleLabelSnapshot}`; age measured from `PostedAtUtc`.
   - The note is shown; the `Queue cut-off reached` badge is shown when `CutoffReached` is true.
3. **Stale or previous-day post.** If a post exists but is not fresh, or belongs to an earlier service day: `DisplayState = Unconfirmed`, label `Unconfirmed today`, secondary text `Last official post {age} ago`. The old state value is **not** shown (D10, BR-03). On the board and window details, an earlier-day post adds `Waiting for the office’s first update today`; a stale same-day post adds `Waiting for a fresh update from the office`. These hints only show during service hours: before `ServiceHoursStart` the hint is `Office updates usually start at {start}` (e.g. `8:00 AM`), and from `ServiceHoursEnd` on there is no hint.
4. **No post ever.** `DisplayState = Unconfirmed`, label `Unconfirmed today`, secondary text `No official post yet`; no waiting hint is shown.

The **student report block** is always rendered separately beneath the official block, never merged into it, and is labelled `Student-reported` (FR-010):

- If `latestReport.ServiceDate == Today()` and that report’s age is within the same staleness threshold, show its level, its age and `1 report today` for one report, or `{n} reports today` otherwise.
- Otherwise show `No recent student reports`.
- On the board and window details, a recent report newer than a fresh official `Closed` post adds `Reported after the office posted Closed`. A report made after an active suspension started adds `Reported during the official suspension`. Otherwise no conflict note is shown; the official state is unchanged.

`Today()` is the Asia/Manila calendar date from `ClockService`; all comparisons use UTC instants (D7).

**Age format** (`AgeFormat` helper used by every source label):

| Age | Rendered |
|---|---|
| < 1 minute | `just now` |
| < 1 hour | `{m} min ago` |
| ≥ 1 hour, same day | `{h} h {m} min ago` |
| previous service day, < 2 days | `yesterday` |
| older | `{d} days ago` |

**Active suspension query** (shared by board, details and map):

```csharp
Suspensions.Where(x => x.StartsAtUtc <= now && x.EndsAtUtc > now)
           .OrderByDescending(x => x.PublishedAtUtc)
           .FirstOrDefault();
```

### Route and component notes

There is no route of its own: the rule lives in `Services/StatusResolver.cs` and is applied by `GET /`, `GET /Board/Cards`, `GET /Board/Office/{id}`, `GET /Window/{id}` and `GET /Map/Pins`. The staleness threshold is edited at `GET/POST /Admin/Settings` (minutes, 30–720, default 240).

### Rules and edge cases

- **Service day beats age.** A post from yesterday is never "today", even if it was posted 10 minutes before midnight; the service day is the Manila calendar date stored on the row.
- **Exact boundary is fresh.** A post exactly at the threshold (`<=`) is still shown as its official state; one minute older flips to `Unconfirmed`.
- **Old state is suppressed, not annotated.** Rule 3 never reveals whether the old value was Open, Limited or Closed, so a stale "Open" cannot be read as current (D10).
- **Student reports stale independently.** A window can be `Unconfirmed today` officially while carrying a fresh student report, or the reverse; neither replaces the other (BR-03).
- **Threshold is global.** `SystemSettings` is a single row (`Id = 1`); changing it invalidates the board cache and broadcasts `boardChanged`, with no restart.
- **No event is needed for a flip.** A quiet board or map corrects staleness through the backstop: every 5 minutes while SignalR is connected, 60 seconds otherwise.

### UI strings

| Context | String |
|---|---|
| Stale/previous-day/no-post state label | `Unconfirmed today` |
| Stale secondary line | `Last official post {age} ago` |
| Previous-day post hint (board/details) | `Waiting for the office’s first update today` |
| Stale same-day post hint (board/details) | `Waiting for a fresh update from the office` |
| Never-posted secondary line | `No official post yet` |
| Fresh state labels | `Open`, `Limited`, `Closed` |
| Student report block label | `Student-reported` |
| No fresh report | `No recent student reports` |
| Report count line | `1 report today` for one; `{n} reports today` otherwise |

## F-004 Official suspension override

**What it does.** A background service polls the PUP feed every 10 minutes (and once at startup), classifies suspension announcements, and saves them add-only. Any active suspension is shown above every office state and overrides it. Admins enter DepEd and Malacañang announcements manually and can also add PUP suspensions manually; nobody can edit or delete one.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-05 | As a student, I want official class/work suspensions shown above office statuses, so that I never get conflicting information on a suspension day. |

### Requirements covered

- **FR-007** — ingest university-wide class and work suspension announcements by polling the official PUP feed; DepEd and Malacañang announcements are entered manually at `/Admin/Suspensions/Create`. *Acceptance:* a suspension published in the PUP feed appears in IskoCheck within 15 minutes, labelled as official with its source; manually entered announcements appear after submission.
- **FR-008** — pin an active official suspension above all office states and override any office status that conflicts with it. *Acceptance:* while a campus-wide suspension is active, no window is shown as Open or Limited. (BR-01, INV-001.)

### Polling and classification

`Services/Suspensions/SuspensionPollingService.cs` is a `BackgroundService` using `PeriodicTimer` every **10 minutes**, plus one run at startup. The 10-minute interval resolves the FSD conflict between the section 5 "30 minutes" wording and the FR-007 15-minute SLA.

Configuration, section `Suspensions` in `appsettings.json`:

| Key | Meaning |
|---|---|
| `PollMinutes` | `10` |
| `Sources` | Array of `{ Name, SourceKind, Url, Format (Rss or Html), ItemSelector (Html only, CSS selector for item links), Enabled (bool, default true) }` |
| `Keywords` | Case-insensitive suspension, area and level term lists used by the classifier |

Polled source:

| Name | SourceKind | URL | Format | Notes |
|---|---|---|---|---|
| `PUP Announcements` | `Pup` | `https://www.pup.edu.ph/rss/announcements/?go=41` | `Rss` | Returns RSS 2.0 served as `text/html` with a UTF-8 BOM; the parser must not rely on content type |

`Services/Suspensions/SuspensionClassifier.cs` applies all case-insensitive keyword lists from config. An item is a suspension iff:

- **(a)** it contains a suspension term (`suspension`, `suspended`, `suspends`, `walang pasok`, `no classes`), **and**
- **(b)** it contains an area term (`Manila`, `Metro Manila`, `NCR`, `nationwide`, `PUP`, `Sta. Mesa`), **and**
- **(c)** for DepEd and Malacanang sources only, it contains a level term (`all levels`, `college`, `tertiary`, `government work`, `work in government`).

Rule (c) is retained for manually-kinded or future sources; there is currently no polled DepEd or Malacanang source.

`Type` is derived from the text: `work` and `class` both present → `ClassesAndWork`; `work` only → `Work`; otherwise `Classes`.

The effective day is the publish day in Asia/Manila, moved to the next day when the text contains `tomorrow` or `bukas`; if the text contains a date equal to publish day + 1, that date wins. `StartsAtUtc` is the start of that Manila day, `EndsAtUtc` the end of it; `PublishedAtUtc` comes from the item and `IngestedAtUtc` from `TimeProvider`.

`ExternalId` = hex SHA-256 of the item link. A duplicate `ExternalId` is skipped, so repeated polls never duplicate a suspension. Fetched rows are saved with `Origin = AutoIngested`. After a new insert the service broadcasts `suspensionChanged()` on `/hubs/status`.

Source failures are non-fatal: the poller logs `Suspension source {Name} failed: {status}` (or the exception) and continues with the remaining sources. Only PUP is configured for polling; DepEd and Malacañang announcements use manual entry at `/Admin/Suspensions/Create`.

### Manual fallback

`GET /Admin/Suspensions` lists ingested and manual entries. `GET/POST /Admin/Suspensions/Create` (Admin only) requires `SourceKind`, `SourceUrl` (absolute `https` URL), `Title`, `Type`, `StartsAt` and `EndsAt` (Manila local, converted to UTC). It saves `Origin = ManualEntry` with `ExternalId` = SHA-256 of `SourceUrl`, so re-submitting the same URL is a duplicate.

**Suspensions have no Edit or Delete action.** The FSD states admins cannot edit or suppress suspensions, and these entities are add-only; this is enforced by the absence of suspension routes and verified by `Suspensions_NoEditOrDeleteRoutes`.

### Routes, controllers and views

| Route | Controller.Action | Access |
|---|---|---|
| `GET /Admin/Suspensions` | `Admin/SuspensionsController.Index` | `Admin` |
| `GET/POST /Admin/Suspensions/Create` | `Admin/SuspensionsController.Create` | `Admin` |

The poller has no HTTP route; it is a hosted service. Views live in `Areas/Admin/Views/Suspensions/`. Rendering is done by the board (`Views/Board/Index.cshtml` banner) and by the resolver for cards, details and pins.

### Rules and edge cases

- **Both class and work suspensions override.** A class-only suspension also closes windows for display purposes; this conservative reading of BR-01/FR-008 is D9. Changing it means editing rule 1 of the resolver to `Type is Work or ClassesAndWork` and amending D9.
- **Automatic suspensions take effect with no admin confirmation.** A classifier false positive therefore blocks the board until `EndsAtUtc`; this is an accepted risk recorded in D5. Keyword tuning and the add-only manual path are the mitigation.
- **Active means `StartsAtUtc <= now < EndsAtUtc`**, regardless of `Type`; the newest `PublishedAtUtc` wins when several overlap.
- **Suspension age uses `PublishedAtUtc`**, not ingestion time, so the displayed age reflects the announcement.
- **Only admin can add**, and only through the manual form; reps and students cannot influence the suspension layer.
- **Source URLs are configuration only.** No user-supplied URL is ever fetched, so the poller cannot be pointed at arbitrary hosts.
- Manual-entry `SourceUrl` must be absolute `https` and is rendered with `rel="noopener noreferrer"`.

### UI strings

| Context | String |
|---|---|
| Window display state during suspension | `Suspended (official)` |
| Card/detail source label | `Official suspension` |
| Banner | `Official suspension · {SourceKind}` |
| SourceKind values | `Pup`, `DepEd`, `Malacanang` |
| Poller failure log | `Suspension source {Name} failed: {status}` |

## F-005 Student queue reports

**What it does.** A student at a window submits how the queue looks — Short, Moderate, Long or Not moving. The report appears on that window beside the official block, labelled `Student-reported`, with its age and the day’s report count.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-06 | As a student at a window, I want to report how long the queue is, so that others can see conditions when staff have not posted. |

### Requirements covered

- **FR-009** — allow a student to submit an on-site queue observation (Short, Moderate, Long, or Not moving) for a window. *Acceptance:* a submitted observation appears on that window within the same page refresh, with its age.
- **FR-010** — display student queue reports beside, and visually distinct from, the official office state, never in its place. *Acceptance:* when both exist, the official state and the student report are shown separately with different labels. (BR-03, INV-003.)

### Routes, controllers and views

| Route | Controller.Action | Access |
|---|---|---|
| `GET /Window/{id}` | `WindowController.Details` | Public; logs `WindowViewed` |
| `POST /Window/{id}/QueueReport` | `WindowController.QueueReport` | Public, policy `public-post`, antiforgery |

`Details` resolves the window status (see [F-003](#f-003-stale-status-handling)), renders the official block, the student-report block and the four-level report form, plus the confirmation form and the decision prompt. View: `Views/Window/Details.cshtml`. The report card is labelled `At the window now`; the confirmation and decision cards are labelled `After your visit`. On success `QueueReport` saves one row and broadcasts `windowUpdated(int serviceWindowId)`, then redirects back to `/Window/{id}#report` with a message in that card. Missing-choice and rejected submissions return to the same card with a warning. An accepted report is refreshed for other visitors already viewing that window’s detail page and appears in open board and map cards without reloading those pages. Detail refresh updates the status/report display without replacing the forms, preserving their current input. These live updates use SignalR when connected, catch up after reconnect, and retain the periodic refresh fallback when SignalR is unavailable.

`GET /Student?returnUrl=...` is the student account page, linked from the sidebar (desktop), the footer (phones) and the report card. Signed out, it offers `Sign in with Google` and `Create an account with Google`; both start the same flow, and the account is created on first sign-in. Signed in, it offers `Continue` (back to the local return URL) and `Sign out`. `GET /Student/SignIn?returnUrl=...` starts Google sign-in (Challenge scheme `Google`); only local return URLs are accepted. It is unavailable (503) when Google credentials are not configured. `POST /Student/SignOut` signs out of the student cookie and requires antiforgery. The Google callback is `/signin-google` and requests only the `openid` scope. A student cookie `ic_student` (scheme `Student`) contains only the `student` claim: hex SHA-256 of `google:` + the Google subject + `Device:Salt`; no Google name or email is stored. The Vercel proxy may not complete sign-in because Google's callback targets the Render host.

Row fields: `ServiceWindowId`, `Level` (`Short` / `Moderate` / `Long` / `NotMoving`), `CreatedAtUtc`, `ServiceDate`, `DeviceHash`.

### Anonymous device identity

- `Middleware/DeviceIdMiddleware` sets cookie `ic_did` (random GUID, HttpOnly, SameSite=Lax, 365 days) only when absent, and stores the id in `HttpContext.Items["ic_did"]`. It runs before the rate limiter so the partition key exists even on a first-visit POST.
- `DeviceHash` = hex SHA-256 of `ic_did` + user-secret `Device:Salt`. Development falls back to `dev-salt` and logs a warning.
- Only the salted hash is stored: no IP address and no raw cookie value is ever persisted.
- The cookie is not an authentication mechanism; it identifies neither the student nor the device model. A separate `ic_student` cookie can identify a Google-authenticated account for repeat-report limits; it contains only a salted hash of the Google subject, never name or email.

### Rules and edge cases

- **First report is anonymous; later reports that service day require Google sign-in.** The device's first queue report on the Manila service day is allowed anonymously. Any further report that day, for any window, requires Google sign-in; it gets `You already reported today. Sign in with Google to report again.` when attempted anonymously.
- **Signed-in repeat limit.** A signed-in account can report a given window at most once per 5 minutes. A repeat is rejected without saving and gets `You reported this window in the last 5 minutes.`
- **Human check on every report.** Turnstile is required for all report submissions and verified server-side through named HttpClient `turnstile` at Cloudflare Siteverify using form field `cf-turnstile-response`. Missing, unsuccessful or failed verification is treated as not human and gets `Please complete the human check and try again.`
- **Global throttle.** All anonymous POSTs use the rate-limiter policy `public-post`: fixed window of 30 POSTs per minute per `ic_did`. Exceeding it returns 429 and saves nothing.
- **Antiforgery on every POST.** A missing or invalid token is rejected before the handler runs.
- **Friendly error pages.** Unknown pages or windows return 404 (`We can’t find that page`); rejected forms return 400 (`That didn’t go through`), and throttled requests return 429 (`Too many tries`). Each keeps its status code and renders inside the layout with a `Back to the board` link to `/`.
- **The report never replaces the official block.** It is rendered below it with its own `Student-reported` label (FR-010).
- **Freshness gate.** A report older than the staleness threshold, or from a previous service day, is not shown as current; the block shows `No recent student reports`.
- **Report count** is the number of `QueueReport` rows for the window on today’s service day, rendered as `1 report today` for one or `{n} reports today` otherwise.
- **Multiple reports coexist.** A fresh report updates the displayed block; older rows stay for the count and for later metrics work. There is no edit or delete path for students.
- The level is a fixed enum; free-text input is not accepted. The form requires a choice. A missing or empty level saves nothing and returns to `#report` with `Choose how long the queue is, then submit.`; an invalid level still returns 400.

### UI strings

| Context | String |
|---|---|
| Block label | `Student-reported` |
| Level options | `Short`, `Moderate`, `Long`, `Not moving` |
| Count line | `1 report today` for one; `{n} reports today` otherwise |
| No fresh report | `No recent student reports` |
| Report newer than a fresh official Closed post | `Reported after the office posted Closed` |
| Report made during an active suspension | `Reported during the official suspension` |
| Report card label | `At the window now` |
| Successful report message | `Thanks, your report is in.` |
| Student sign-in link (sidebar on desktop, footer on phones) | `Student sign in`, or `Student account` when signed in with Google |
| Missing queue level warning | `Choose how long the queue is, then submit.` |
| Repeat-report sign-in message | `You already reported today. Sign in with Google to report again.` |
| Five-minute repeat message | `You reported this window in the last 5 minutes.` |
| Human-check failure message | `Please complete the human check and try again.` |

## F-006 "Was it right?" confirmations

**What it does.** After visiting, a student marks whether the reported status matched reality. Confirmations are stored per window and service day for operational records; no reliability indicator is calculated or shown.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-07 | As a student who went to campus, I want to mark whether the status matched reality, so that everyone can judge how reliable each office’s updates are. |

### Requirements covered

- **FR-011** — allow a student to record "Went today: matched" or "Went today: didn’t match" for a window. *Acceptance:* the confirmation is stored against the window and service day.
- **FR-012** — record student confirmations. The former per-office reliability indicator was removed from the window page at the owner's request in December 2026; confirmations are still collected.

### Routes, controllers and views

| Route | Controller.Action | Access |
|---|---|---|
| `POST /Window/{id}/Confirmation` | `WindowController.Confirmation` | Public, policy `public-post`, antiforgery |

The form is on `Views/Window/Details.cshtml` and is reachable from each map window card via its link to `/Window/{id}` (FR-018). The POST saves `Confirmation` with `ServiceWindowId`, `ServiceDate` (today, Manila), `Matched` (bool), `CreatedAtUtc`, `DeviceHash`, then redirects back to `/Window/{id}#confirm` with a message in that card. Missing-choice and duplicate submissions return to the same card with a warning.

### Confirmations

Confirmations are stored per window and service day. They remain available for operational records but are not summarized or displayed as a reliability indicator.

### Rules and edge cases

- **One confirmation per window per device per service day**, enforced by the unique index `(ServiceWindowId, ServiceDate, DeviceHash)`. A repeat is rejected without saving and gets `You already confirmed this window today.`
- **Today’s answer stays visible.** A device that already confirmed today sees its answer marked, both buttons disabled and `You answered today. You can answer again tomorrow.`
- **A missing choice saves nothing** and returns to `#confirm` with `Choose whether the status matched what you saw.`
- **A confirmation is bound to the service day**, not to a specific `OfficeStatus` row; it judges the day’s window status as a whole.
- **Both answers are stored.** "Matched" and "didn’t match" are recorded as `Matched = true/false`; no reliability percentage is calculated or displayed.
- **Anonymous and unauthenticated.** The first report per device per Manila service day needs no sign-in. Further reports that day require Google sign-in; no name or email is stored. The student cookie stores only the salted SHA-256 subject hash, and anonymous device identity remains a salted `DeviceHash`; no IP address or raw cookie value is persisted.
- Rate limiting and antiforgery apply as in F-005; Turnstile applies to every queue report. Queue-report sign-in and five-minute account limits do not change the once-per-day confirmation rule.

### UI strings

| Context | String |
|---|---|
| Confirmation choices | `Went today: matched`, `Went today: didn’t match` |
| Confirmation card label | `After your visit` |
| Successful confirmation message | `Thanks, your answer helps the next student.` |
| Missing choice warning | `Choose whether the status matched what you saw.` |
| Already answered reminder | `You answered today. You can answer again tomorrow.` |
| Duplicate TempData message | `You already confirmed this window today.` |

## F-007 Campus map

**What it does.** `/Map` shows the PUP Main Campus on a bounded MapLibre GL map (2D/3D). Active offices with confirmed in-campus coordinates appear as markers, grouped when they share a coordinate. Each marker carries the most favourable displayed state of its offices; selecting it opens a side panel on desktop or a bottom sheet on phones with office windows and links to their details. Unplaced offices remain on the board, not the map. Admins place and move pins without a code change.

### User stories

| ID | Story (FSD summary) |
|---|---|
| US-08 | As a student, I want to see a map of the PUP campus with every office marked and its current status, so that I can find where to go without asking around. |

### Requirements covered

- **FR-016** — display the PUP Main Campus and mark active offices with confirmed in-campus coordinates. *Acceptance:* every eligible office is included; offices sharing a coordinate share one marker, and offices without a confirmed location remain accessible on the board.
- **FR-017** — show on each pin the current state, source and age of that office, using the same rules as the status board, and show the active official suspension on every pin while one applies. *Acceptance:* a window posted as Open one hour ago shows Open with its age; a stale status shows "Unconfirmed today"; during a campus-wide suspension no pin shows Open or Limited.
- **FR-018** — open that office’s status details when its pin is selected, and let the student report the queue or confirm the status from there. *Acceptance:* selecting a pin shows the state, note, cut-off flag, source and age, with the queue report and confirmation actions available.
- **FR-019** — allow a system administrator to place and move an office’s pin on the map without a code change. *Acceptance:* an office added or moved by an administrator appears at the new place on the next map load. (BR-03.)

### Routes, controllers and views

| Route | Controller.Action | Access | Purpose |
|---|---|---|---|
| `GET /Map` | `MapController.Index` | Public | Map page; logs `MapViewed` |
| `GET /Map/Pins` | `MapController.Pins` | Public | JSON payload for all pins |
| `GET/POST /Admin/Offices/{id}/Pin` | `Admin/OfficesController.Pin` | `Admin` | Draggable marker; saves `Latitude`/`Longitude` |

Views: `Views/Map/Index.cshtml`; client: `wwwroot/js/map.js` with MapLibre GL from `wwwroot/lib/maplibre-gl/`. The public map uses the OpenFreeMap style and includes a WebGL fallback message. Only the admin pin page uses Leaflet. `Services/CampusBounds.cs` defines the extent of OSM building centroids from `data/pup-main-offices.json` plus roughly 45 m: south **14.5962**, west **121.0037**, north **14.6000**, east **121.0115**. The page passes these bounds through `data-bounds`; MapLibre fits the campus with `fitBounds`, sets the minimum zoom to that fit and limits panning to half a screen beyond the campus view. Coordinates are optional; no location is invented for unplaced offices.

### `/Map/Pins` payload

One entry per active office with both coordinates inside the campus bounds (the client groups entries at identical coordinates into one marker):

```json
{
  "officeId": 1,
  "name": "Office of the University Registrar",
  "building": null,
  "lat": 14.5979,
  "lng": 121.0108,
  "worstState": "Open",
  "windows": [
    {
      "id": 1,
      "name": "Window 1 – Records Request",
      "displayState": "Limited",
      "label": "Official office · Registrar window rep",
      "source": "Official office · Registrar window rep",
      "age": "12 min ago",
      "cutoff": true,
      "note": "Only 20 numbers left",
      "studentReport": "Long · 3 min ago · 4 reports today"
    }
  ],
  "suspension": null
}
```

The same `StatusResolver` produces these values, so a pin can never disagree with the board (FR-017).

### Pin colour and precedence

`worstState` is the active suspension when one applies. Otherwise it is the **most favourable** displayed window state of the office, in the order **Open > Limited > Closed > Unconfirmed**:

| State | Colour |
|---|---|
| `Open` | green |
| `Limited` | amber |
| `Closed` | red |
| `Unconfirmed` | grey |
| `Suspended` | purple |

"Most favourable" means one open window keeps the office green even if a sibling window is closed. A grouped marker uses the most favourable state across its offices; a suspension makes every marker purple. A legend with all five colours is always visible.

Selecting a single-office marker opens a panel with the office, its building and the same status-board cards. Selecting a grouped marker first lists every office at that coordinate (status pin, name and how many windows are serving now, open offices first); choosing one shows its cards with a back button to the list. Live refreshes keep the open view. On phones the panel is a scrollable bottom sheet; on desktop it docks beside the map. Each card links to `/Window/{id}`, which hosts the queue report and confirmation forms (FR-018).

### Real-time refresh

`wwwroot/js/map.js` subscribes to `/hubs/status`: `windowUpdated(int serviceWindowId)`, `suspensionChanged()` and `boardChanged()` cause a refetch of `GET /Map/Pins`, debounced 1 s. It catches up on reconnect and refetches every 5 minutes while SignalR is connected, 60 seconds otherwise. An active suspension recolours every marker purple and shows the banner above the map. SignalR uses LongPolling only on `*.vercel.app`, WebSockets or LongPolling elsewhere.

### Admin pin tool

`GET /Admin/Offices/{id}/Pin` renders a draggable Leaflet marker at the office’s coordinates, or the campus centre when unplaced. `POST` saves the dropped `Latitude` and `Longitude` (decimal 9,6), broadcasts `boardChanged` and redirects back to the office list. Antiforgery and `Admin` area authorisation apply.

- Open **Pin** beside an office in the admin office list, then drag the marker or edit **Latitude** / **Longitude**. Dragging fills six decimal places; changing either input moves the marker. **Save** submits the normal antiforgery-protected form.
- The pin tool requires both coordinates inside the same `CampusBounds` as the public map. Dragging outside snaps back; out-of-campus submissions show `Pick a location inside the PUP Main Campus.` without changing the stored pin. Unknown office IDs return 404.
- The tool is Admin-only: anonymous visitors go to login and office representatives are denied access. `AdminPinMove_AppearsOnNextLoad` verifies the saved coordinates appear on the next `GET /Map/Pins`.

### Admin office management

`/Admin/Offices` lists offices with **Update status**, **Edit**, **Pin**, **Deactivate/Reactivate** and **Delete** actions. A search box above the list filters it as you type by office name, kind (English or Tagalog) or building, like the office search on `/Admin/Status`. `GET/POST /Admin/Offices/Create` and `/Admin/Offices/Edit/{id}` manage office details. Building and coordinates are optional: supply both coordinates or neither; supplied coordinates must be inside campus bounds. Unplaced entries show `Location not yet confirmed` / `Not on map`.

`POST /Admin/Offices/Deactivate/{id}` hides the office from public views without removing history; `Reactivate` restores it. `POST /Admin/Offices/Delete/{id}` permanently removes the office, its windows, statuses, queue reports, confirmations and representative assignments. Usage events remain, with their `ServiceWindowId` cleared. These writes are Admin-only, antiforgery-protected and broadcast `boardChanged`.

### Shared real-time events

`BroadcastCoalescer` evicts the board output-cache tag on writes. `windowUpdated(serviceWindowId)` coalesces per-window notifications over 5 seconds; `suspensionChanged()` announces suspension changes; `boardChanged()` announces admin office/window/settings changes and multi-window status posts. Board, map and admin window-status refreshes consume these events; collapsed board offices stay lazy.

### Rules and edge cases

- **One marker per distinct coordinate.** Inactive, unplaced and off-campus offices have no pin. Eligible offices with no active windows have state `Unconfirmed` unless suspended.
- **Suspension wins over all window states** on the pin (FR-017, BR-01), and during it no pin may be Open or Limited.
- **Stale windows show `Unconfirmed today` on the pin**, never the old state.
- **Source and age always travel with the state**, including in the selected office's map cards (FR-005/FR-017).
- **Map is optional to navigation, not to correctness.** If the map is unavailable the board still lists every window; the dependency is a confirmed base map and correct coordinates, not a third-party key.
- **No turn-by-turn or indoor maps** (out of scope F-102).
- Tiles are fetched from OpenStreetMap by the browser; no user identifier is sent to the tile server by the application.

### UI strings

| Context | String |
|---|---|
| Map office panel card link | `/Window/{id}` |
| Grouped-marker panel kicker | `{n} offices here` |
| Grouped-marker office row | Status pin, office name, `{n} windows · {k} serving now` / `none serving now` / `Suspended` |
| Office view back button | `All {n} offices here` |
| Office panel board link | `Open on board ›` |
| Legend state labels | `Open`, `Limited`, `Closed`, `Unconfirmed` |
| Legend suspension label | `Suspended (official)` |
| Suspension source in banner | `Official suspension` |
| Map attribution | `© OpenStreetMap contributors` |

## Out of scope (Won't stories)

Two FSD user stories are explicitly **Won't** for this release and must not be implemented:

| ID | Story | Why it is excluded |
|---|---|---|
| US-09 | As a student, I want to follow an office and be notified when its state changes, so that I don’t have to keep checking. | Per-office following and push notifications are deferred to F-103; the MVP is mobile web with no notifications. |
| US-10 | As a student, I want a prediction of when a window usually fills up, so that I can plan my arrival time. | Queue cut-off prediction and forecasting are deferred to F-101; the MVP reports observed state and reports only. |

## Built-in rules

### FR-013 No personal names

Official posts are identified only by the non-identifying role label snapshotted at post time, e.g. `Registrar window rep` or `Cashier window rep`, rendered as `Official office · {RoleLabelSnapshot}`. No staff or student name appears on any public page (BR-04, INV-004). Enforced by construction: public view models never carry `PostedByUserId`, user name or email; `PostedByUserId` exists only for internal audit; the board, window details, map payload and map panel expose only `RoleLabelSnapshot` and `DeviceHash`-based counts. The manual review checklist in [testing.md](testing.md) greps views and view models for `UserName`/`Email` and inspects the public pages. Test reference: `PublicPages_NeverContainRepEmailOrName`.

### Privacy and data retention

Queue reports, confirmations (answers), and usage events, including their attached `DeviceHash` and `StudentHash` values, are automatically deleted after 90 days by the daily `DataRetentionService`. Metrics can only cover data retained from the last three months.

### FR-014 No payments

The system never collects, processes, stores or transmits a student payment, tuition amount, fee or payment credential (BR-02, INV-002). No entity has a payment, amount, fee or credential field; no form, view model or endpoint accepts one. This is checked by a manual payment-field review of the schema, forms and routes recorded in [testing.md](testing.md); there is no automated test for it.

### FR-015 Usage counting and weekly metrics

Anonymous `UsageEvent` rows are recorded so the team can produce the FSD section 1.3 success metrics (Should priority). `Type` is one of `BoardViewed`, `MapViewed`, `WindowViewed`, `DecisionReported`, plus `Value` for decisions, `ServiceWindowId` where relevant, `DeviceHash`, `ServiceDate` and `CreatedAtUtc`. No name, email or IP is stored.

**Decision prompt.** After visiting, the window details page asks the student what they did, posting to `POST /Window/{id}/Decision` (public, policy `public-post`, antiforgery) with `Value` = `Went`, `DidNotGo` or `WentLater`, saved as `UsageEvent` type `DecisionReported`. Each submission is one row; no personal data is attached. The card is labelled `After your visit`; a successful submission returns to `/Window/{id}#decide` with `Thanks, noted.` in that card. The device’s last decision today is marked when it returns; the buttons stay enabled so it can choose again. Invalid decisions still return 400.

**Metrics page.** `GET /Admin/Metrics?weekStart=yyyy-MM-dd` (Admin only, `Admin/MetricsController`) shows a Monday-start week computed by `Services/MetricsService.cs`:

1. **Pre-trip checks.** Count of `DecisionReported` rows with `Value` = `DidNotGo` or `WentLater`, plus unique `(DeviceHash, ServiceDate)` pairs that have any of `BoardViewed`, `MapViewed`, `WindowViewed`, shown as "check-days".
2. **Office post days.** Per office, the number of distinct `ServiceDate` values with at least one non-admin `OfficeStatus`, divided by the number of weekdays in the selected range. Posts by Admin-role users are excluded from post-days and ratios.
3. **Median status age.** Excluding posts by Admin-role users, sample each window every 15 minutes on weekdays between `ServiceHoursStart` and `ServiceHoursEnd`; at each tick the age is tick minus the latest same-day post at or before the tick. Ticks with no same-day post are excluded; report the median in minutes.
4. **Decisions changed.** The share of `DecisionReported` rows whose `Value` is not `Went`, plus the raw count per value.

These counts are the only use of `UsageEvent`; there is no analytics third party, no advertising identifier and no cross-site tracking. `ServiceHoursStart`/`ServiceHoursEnd` and the metrics definitions are in [data-model.md](data-model.md).

## Traceability

Test names are defined in [testing.md](testing.md); `Resolve_*`, `Classifier_*` and `Metrics_*` are unit tests, the rest are integration tests.

| FR | Requirement (short) | Feature | Component(s) | Test(s) |
|---|---|---|---|---|
| FR-001 | Rep or admin sets Open/Limited/Closed | F-001 | Rep and Admin `StatusController`, `StatusPostingService`, `StatusHub` | `PostStatus_AssignedRep_AppearsOnBoard`, `Bulk_posts_to_active_windows_and_public_snapshot_reflects_status`, `Individual_override_changes_only_the_selected_window` |
| FR-002 | Optional note and cut-off flag on a status | F-001 | `StatusPostingService`, `OfficeStatus`, `_OfficeWindows` | `PostStatus_NoteAndCutoff_ShownOnBoard`, `Bulk_posts_to_active_windows_and_public_snapshot_reflects_status` |
| FR-003 | Rep assignments enforced; active admins post separately | F-001 | Rep and Admin `StatusController`, Identity roles, `RepWindowAssignment` | `PostStatus_UnassignedWindow_Returns403AndSavesNothing`, `PostStatus_InactiveRep_IsSignedOut`, `Pages_and_posts_reject_non_admins`, `Inactive_targets_and_inactive_admin_cannot_post` |
| FR-004 | Anonymous board lists every active office; lazy windows | F-002 | `BoardController.Index/Cards/Office`, `_Cards`, `_OfficeWindows`, `board.js` | `Board_Anonymous_ShowsAllActiveWindows`, `Unknown_location_stays_on_board_and_can_be_placed_with_pin_tool`, `Cards_revalidate_without_a_body_and_admin_write_changes_the_etag` |
| FR-005 | Every window entry has a source and an age | F-002 | `StatusResolver`, `_OfficeWindows`, age helper | `Board_EveryEntryHasSourceAndAge` |
| FR-006 | "Unconfirmed today" when not today or too old | F-003 | `StatusResolver`, `SystemSettings` | `Resolve_PostOlderThanThreshold_ReturnsUnconfirmed`, `Resolve_PreviousDayPost_ReturnsUnconfirmed`, `Resolve_FreshPost_ShowsStateWithRoleLabel` |
| FR-007 | Ingest official suspensions within 15 minutes | F-004 | `SuspensionPollingService`, `SuspensionClassifier`, `Suspension` | `Classifier_PupManilaSuspension_Detected`, `Classifier_DepEdWithoutLevelTerm_NotSuspension`, `Classifier_TomorrowKeyword_SetsNextServiceDay`, `Poller_DuplicateItem_InsertedOnce`, `Poller_SourceFails_LogsAndContinues` |
| FR-008 | Active suspension overrides and pins above | F-004 | `StatusResolver` rule 1, `BoardController`, `Suspension` | `Resolve_ActiveSuspension_NeverOpenOrLimited`, `Board_ActiveSuspension_ShowsBannerAboveCards`, `Suspensions_NoEditOrDeleteRoutes` |
| FR-009 | Student submits a queue observation | F-005 | `WindowController.QueueReport`, `QueueReport`, `DeviceIdMiddleware` | `QueueReport_Submitted_ShowsOnWindowWithAge`, `QueueReport_SecondReportSameDay_RequiresSignIn`, `SignedIn_SameWindowWithin5Min_Rejected`, `QueueReport_FailedHumanCheck_SavesNothing` |
| FR-010 | Reports shown beside, not instead of, official state | F-005 | `StatusResolver` student block, `Views/Window/Details.cshtml` | `Resolve_StudentReport_SeparateFromOfficialState` |
| FR-011 | Record "Went today: matched / didn’t match" | F-006 | `WindowController.Confirmation`, `Confirmation` | `Confirmation_Stored_AgainstWindowAndServiceDay`, `Confirmation_SecondSameDay_Rejected` |
| FR-012 | Confirmation records remain collected; no reliability indicator is displayed | F-006 | `WindowController.Confirmation`, `Confirmation` | `Confirmation_Stored_AgainstWindowAndServiceDay`, `Confirmation_SecondSameDay_Rejected` |
| FR-013 | No staff or student names; role label only | Built-in rules | `RoleLabelSnapshot`, public view models, views | `PublicPages_NeverContainRepEmailOrName` + manual privacy checklist in [testing.md](testing.md) |
| FR-014 | No payment data anywhere | Built-in rules | Schema, view models, controllers | Manual payment-field review checklist in [testing.md](testing.md) (no automated test) |
| FR-015 | Anonymous usage events feed weekly metrics | Built-in rules | `UsageEvent`, `WindowController.Decision`, `MetricsService`, `Admin/MetricsController` | `Metrics_MedianStatusAge_ExcludesTicksWithoutSameDayPost`, `Metrics_DecisionsChanged_CountsNonWent`, `Metrics_OfficePostDays_DividesByWeekdays` |
| FR-016 | Map includes placed in-campus offices; shared markers | F-007 | `CampusBounds`, `MapController.Pins`, `map.js`, MapLibre GL | `MapPins_OnePinPerActiveOffice`, `Pins_omits_legacy_outside_offices_and_includes_campus_offices`, `Unknown_location_stays_on_board_and_can_be_placed_with_pin_tool` |
| FR-017 | Pin state follows board rules; suspension overrides | F-007 | `StatusResolver`, `MapController.Pins`, grouped markers in `map.js` | `MapPins_ActiveSuspension_NoOpenOrLimitedPin`, `MapPins_PinState_FollowsPrecedence` |
| FR-018 | Pin opens full details with report/confirm actions | F-007 | `/Map/Pins`, `Views/Window/Details.cshtml` | `MapPins_WindowEntriesCarryFullStatus`, `WindowDetails_ShowsReportAndConfirmationForms` |
| FR-019 | Admin manages optional locations and moves bounded pins | F-007 | `Admin/OfficesController`, `OfficeFormViewModel`, `CampusBounds` | `AdminPinMove_AppearsOnNextLoad`, `Create_rejects_out_of_campus_coordinates_without_creating_an_office`, `Pin_requires_both_coordinates_even_when_office_is_unplaced`, `Admin_delete_cascades_window_history_preserves_usage_and_refreshes_public_views` |
