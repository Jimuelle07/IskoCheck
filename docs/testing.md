# Testing

How IskoCheck is verified: unit tests for the time and rule logic, integration tests over the real HTTP pipeline and a real SQL Server database, and a short manual review list for the requirements that only a human can judge. Every named test below maps to one requirement from [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf); the same names are used in the [features](features.md) traceability table and in the [roadmap](roadmap.md) exit checks.

## Test levels

|Level|What it exercises|Runs against|Used for|
|---|---|---|---|
|Unit|`StatusResolver`, `SuspensionClassifier`, `ReliabilityService`, `MetricsService` — pure inputs and outputs|No database, no HTTP; injected `FakeTimeProvider`|Status precedence, staleness, classifier keywords, 15-minute and same-day limits expressed as service logic, reliability arithmetic, metric arithmetic|
|Integration|Controllers, filters, antiforgery, Identity, EF Core mappings and migrations, JSON endpoints, the poller's single pass|`WebApplicationFactory<Program>` and SQL Server 2025 with `Server=localhost\SQLEXPRESS;Database=IskoCheck_Test;Trusted_Connection=True;MultipleActiveResultSets=true;Encrypt=True;TrustServerCertificate=True`|Routes, authorization, persistence, unique indexes, rendered HTML payloads, `/Map/Pins` JSON, poller ingestion|
|Manual review|What needs eyes: 360 px layout, tap targets, privacy wording, absence of payment fields|A browser at 360 px and a second browser|FR-013, FR-014 and the NFRs listed at the end|

There is no browser automation in this phase. The board's live-refresh path is covered by the manual 60-second check; the server side of it is covered by the resolver and event-emitting save paths.

## Project and folder layout

```
IskoCheck.Tests/
  Unit/
    StatusResolverTests.cs
    SuspensionClassifierTests.cs
    ReliabilityServiceTests.cs
    MetricsServiceTests.cs
  Integration/
    PostStatusTests.cs
    BoardTests.cs
    WindowDetailsTests.cs
    QueueReportTests.cs
    ConfirmationTests.cs
    SuspensionTests.cs
    MapPinsTests.cs
    AdminTests.cs
    PrivacyTests.cs
  Fixtures/
    DatabaseFixture.cs
    IskoCheckWebApplicationFactory.cs
    StubHttpMessageHandler.cs
    AntiforgeryHelper.cs
    Rss/pup-announcements.xml
    Rss/deped-news.xml
```

`IskoCheck.Tests` is the xUnit template project plus:

- `Microsoft.AspNetCore.Mvc.Testing`
- `Microsoft.EntityFrameworkCore.SqlServer`
- `Microsoft.Extensions.TimeProvider.Testing` (supplies `FakeTimeProvider`)

The web project exposes its entry point to the test project by ending `Program.cs` with `public partial class Program { }` — top-level statements compile to an internal `Program`, and `WebApplicationFactory<Program>` needs it public.

## Test host configuration

`IskoCheckWebApplicationFactory` builds the real app with these overrides, applied through `ConfigureAppConfiguration` and `ConfigureTestServices`:

|Setting|Test value|Why|
|---|---|---|
|`ConnectionStrings:DefaultConnection`|`Server=localhost\SQLEXPRESS;Database=IskoCheck_Test;Trusted_Connection=True;MultipleActiveResultSets=true;Encrypt=True;TrustServerCertificate=True`|Separate database, never the developer's `IskoCheck`. The environment variable `ConnectionStrings__DefaultConnection` overrides this default on any machine; CI sets it to the SQL Server 2025 container. `DatabaseFixture` refuses to run (and never drops anything) unless the database name ends in `_Test`, because the same variable also configures the app and could otherwise point at the developer's real `IskoCheck` database.|
|`Seed:AdminEmail`, `Seed:AdminPassword`|empty strings|`DbSeeder` logs the seed-skip warning and creates nothing, so tests never depend on user-secrets on the machine.|
|`Device:Salt`|`test-salt`|Deterministic `DeviceHash` values without requiring the developer secret.|
|`Suspensions:PollMinutes`|`10`|Same as production; the hosted timer is not what the tests rely on.|
|`TimeProvider`|a shared `FakeTimeProvider` fixed at a known UTC instant|Tests advance the clock explicitly instead of sleeping.|
|`SuspensionPollingService`|hosted-service registration removed|No background HTTP traffic during ordinary tests. Poller tests invoke its single pass explicitly (below).|

The factory runs the app in the `Testing` environment. It does not run migrations or `DbSeeder` at startup; the database fixture owns both so the lifecycle is visible in one place. Tests create their own roles, users, offices and windows through the fixture helpers; nothing depends on order between tests.

## Test database lifecycle

`DatabaseFixture` is a shared xUnit collection fixture (`[CollectionDefinition("Integration")]` with `ICollectionFixture<DatabaseFixture>`), so exactly one instance exists per test run:

1. On first use, open the test host once and call `Database.EnsureDeletedAsync()` then `Database.MigrateAsync()`.
2. Seed the `Admin` and `OfficeRep` roles.
3. Expose helpers: `CreateOffice`, `CreateWindow`, `CreateUserAsync` (with role), `AssignWindowAsync`, `Advance(TimeSpan)`, `NewClient()`.

The database is dropped and re-migrated once per run, not once per test. Integration test classes join the `"Integration"` collection, which xUnit runs serially; unit tests stay parallel. Each test makes its own offices, windows and users with a unique suffix, so serial execution needs no truncation between tests. The whole run is therefore reproducible from `dotnet test` with no manual database step beyond having the SQLEXPRESS instance running.

Integration tests that need history (a post from yesterday, five confirmations) insert those rows through the `AppDbContext` resolved from the factory's scope; user-initiated actions go through HTTP so the pipeline under test is real.

## Authentication in tests

Reps and admins are authenticated the way a person is: by posting the login form.

- `AntiforgeryHelper.LoginAsync(client, email, password)` performs `GET /Account/Login`, reads the hidden `__RequestVerificationToken` input from the HTML, then posts `Email`, `Password`, `__RequestVerificationToken` as form content.
- Every subsequent POST in a test (rep status, admin create, window queue report) first GETs the page that renders that form and extracts the same hidden field. The antiforgery cookie and the auth cookie stay in the `HttpClient`'s cookie container.
- Tests keep the default `HttpClient` redirect behaviour (`AllowAutoRedirect = false` where the status code matters) so a `403` is observable and a successful post's `302` can be asserted.

This is deliberate. Forging an authentication cookie or replacing the authorization filter with a test stub would skip exactly the code FR-003 depends on: role membership, `IsActive`, the assignment check, lockout and antiforgery. Logging in through `/Account/Login` also proves the custom account views and their forms keep working after refactors. The only test-side shortcut is user creation through `UserManager` in the fixture, which uses the same hasher and stores the same rows the admin screen writes.

`PostStatus_InactiveRep_Returns403` logs in while the rep is active, then sets `IsActive = false` on the user through the fixture. The login refusal is a separate expected behaviour; this test targets the rep POST guard, which must still return 403 for a session that was valid a moment ago.

## Unit test conventions

- Construct `StatusResolver` directly with entity instances and a `FakeTimeProvider`; assert the returned view object's `DisplayState`, label, source, age text, banner fields and student-report block. No mocking framework.
- `SuspensionClassifier` is constructed with the keyword lists from the real configuration shape; feed it title/link/publish date and assert classification, `Type`, effective Manila day and `ExternalId`.
- `ReliabilityService` and `MetricsService` are fed lists of confirmations, statuses, decisions and usage events with explicit dates; assert exact strings such as `67% matched · 6 confirmations, last 30 days` and numeric results.
- Age text cases are pinned to the shared format: `just now` under one minute, `{m} min ago`, `{h} h {m} min ago`, `yesterday`, `{d} days ago`.

## Suspension poller tests

The poller uses `IHttpClientFactory` (named client `suspensions`), which is the seam the tests replace:

- `StubHttpMessageHandler` maps request URIs to fixture files under `Fixtures/Rss/` or to a `403 Forbidden` response, without touching the network.
- The factory's `ConfigureTestServices` registers `AddHttpClient("suspensions").ConfigurePrimaryHttpMessageHandler(() => stub)` for poller tests only.
- The poller exposes its single pass as `PollOnceAsync(CancellationToken)`, the same method the startup run and the timer loop call. Tests resolve `SuspensionPollingService` from a scope and call it once or twice; they never start the `BackgroundService` timer. That makes ingestion deterministic and keeps the suite fast.
- `Poller_DuplicateItem_InsertedOnce` calls the pass twice with the same fixture; the unique `ExternalId` index must leave one row.
- `Poller_SourceFails_LogsAndContinues` serves `403` for the PCO URL and a valid PUP fixture; the test asserts the PUP suspension was inserted, the run did not throw, and the captured log contains `Suspension source PCO News Releases failed: Forbidden`.

## Running the tests

Prerequisite: the SQL Server 2025 `SQLEXPRESS` instance used for development is running (see [setup troubleshooting](setup.md#troubleshooting)), or a local SQL Server 2025 Docker container is running with the override below.

```bash
dotnet test
dotnet test --filter "FullyQualifiedName~Resolve_"
dotnet test --filter "FullyQualifiedName~PostStatus_UnassignedWindow"
dotnet test --filter "FullyQualifiedName~Unit"
dotnet test --no-build
```

For the Docker database (`mcr.microsoft.com/mssql/server:2025-latest`) instead of the Windows instance, set the override before the run (PowerShell). Use the password configured for the local container; never commit it:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=localhost,1433;Database=IskoCheck_Test;User ID=sa;Password=<StrongPass!1>;Encrypt=True;TrustServerCertificate=True"
dotnet test
```

Each test uses a fresh `HttpClient`, so each gets its own `ic_did` cookie and its own `public-post` partition; the 30-per-minute limit is never tripped by the suite itself. If a previous crashed run left `IskoCheck_Test` in use, drop it with `dotnet ef database drop --force --project IskoCheck.Web --connection "<test connection string>" -- --environment Development` or restart the SQLEXPRESS service in elevated PowerShell with `Restart-Service 'MSSQL$SQLEXPRESS'`, then rerun.

## Named tests

Every test below is the canonical name used in the [features](features.md) traceability table and in the milestone exit checks of the [roadmap](roadmap.md). One row per test; each FR has at least one row.

### Unit tests

|Test|Kind|FR|Given / When / Then|
|---|---|---|
|`Resolve_PostOlderThanThreshold_ReturnsUnconfirmed`|Unit|FR-006|Given threshold 240 min, the clock at 13:00, and an `Open` post at 08:00 with today's service date. When resolved. Then `DisplayState = Unconfirmed`, label `Unconfirmed today`, secondary `Last official post 5 h 0 min ago`, and no `Open` state is exposed — the FSD example of a 4-hour limit and a 5-hour-old post.|
|`Resolve_PreviousDayPost_ReturnsUnconfirmed`|Unit|FR-006|Given an `Open` post from yesterday 16:00, today 09:00, threshold 240 min. When resolved. Then `Unconfirmed today` with `Last official post yesterday`; the previous state is not shown.|
|`Resolve_FreshPost_ShowsStateWithRoleLabel`|Unit|FR-006|Given an `Open` post 2 hours ago today, threshold 240 min, snapshot `Registrar window rep`. When resolved. Then `DisplayState = Open`, source `Official office · Registrar window rep`, age `2 h 0 min ago`, note and cut-off badge as posted.|
|`Resolve_PreviousDayPost_HintsFirstUpdate`|Unit|FR-006|Given an official post from an earlier service day. When resolved. Then the hint is `Waiting for the office’s first update today`.|
|`Resolve_PreviousDayPost_HintFollowsServiceHours`|Unit|FR-006|Given an earlier-day post. When resolved at 07:30, 09:00, 16:59, 17:00 and 21:00 Manila. Then the hint is `Office updates usually start at 8:00 AM` before opening, the first-update hint during hours, and none from closing.|
|`Resolve_StaleSameDayPost_HintsFreshUpdate`|Unit|FR-006|Given a same-day official post past the staleness threshold. When resolved. Then the hint is `Waiting for a fresh update from the office`.|
|`Resolve_NoPost_OrFreshPost_HasNoHint`|Unit|FR-006|Given no official post or a fresh official post. When resolved. Then no waiting hint is shown.|
|`Resolve_ActiveSuspension_NeverOpenOrLimited`|Unit|FR-008|Given an active `Classes` suspension and a fresh `Open` post. When resolved. Then `Suspended (official)`, source `Official suspension`, age measured from `PublishedAtUtc`, office note and cut-off hidden, source link present; never `Open`/`Limited`.|
|`Resolve_StudentReport_SeparateFromOfficialState`|Unit|FR-010|Given a fresh official `Closed` and a `Short` report today. When resolved. Then the official block is `Closed` and the separate student block is `Student-reported`, `Short`, with its own age and `1 report today`; neither replaces the other.|
|`Resolve_ReportCount_SingularForOne_PluralOtherwise`|Unit|FR-010|Given a recent student report and today's report count. When resolved. Then one renders `1 report today`; other counts render `{n} reports today`.|
|`Resolve_ReportAfterClosedPost_FlagsConflict`|Unit|FR-010|Given a recent report newer than a fresh official `Closed` post. When resolved. Then the student block adds `Reported after the office posted Closed` without changing the official state.|
|`Resolve_ReportBeforeClosedPost_OrOpenPost_NoConflict`|Unit|FR-010|Given a report older than the official `Closed` post, or a fresh official `Open` post. When resolved. Then the student block has no conflict note.|
|`Resolve_ReportDuringSuspension_FlagsConflict`|Unit|FR-008|Given an active suspension and a recent report after its start. When resolved. Then the student block adds `Reported during the official suspension` and the official state remains suspended.|
|`Classifier_PupManilaSuspension_Detected`|Unit|FR-007|Given PUP item `PUP Manila suspends classes, work on Oct 30`. When classified. Then it is a suspension, `Type = ClassesAndWork`, `ExternalId` is the SHA-256 of the link, and the window is the Manila day 2026-10-30 (`StartsAtUtc` 2026-10-29T16:00Z, `EndsAtUtc` 2026-10-30T16:00Z).|
|`Classifier_DepEdWithoutLevelTerm_NotSuspension`|Unit|FR-007|Given a DepEd item with `suspension` and `Manila` but no level term. When classified. Then it is not a suspension (condition c fails for DepEd/Malacanang sources).|
|`Classifier_TomorrowKeyword_SetsNextServiceDay`|Unit|FR-007|Given a Manila-area item published 2026-10-29 containing `walang pasok tomorrow`. When classified. Then the effective service day is 2026-10-30, not the publish day.|
|`Reliability_UnderFiveConfirmations_ShowsNotEnough`|Unit|FR-012|Given four confirmations in the last 30 service days for the office's windows. When computed. Then the text is exactly `Not enough confirmations yet`.|
|`Reliability_NewConfirmation_UpdatesPercentage`|Unit|FR-012|Given five confirmations, three matched. When computed. Then `60% matched · 5 confirmations, last 30 days`; after one more matched confirmation, `67% matched · 6 confirmations, last 30 days`; a confirmation dated 31 service days ago is excluded.|
|`Metrics_MedianStatusAge_ExcludesTicksWithoutSameDayPost`|Unit|FR-015|Given service hours 08:00–17:00 and 15-minute ticks, a window with a 09:00 post on one weekday and no post at all on the next. When the median age is computed. Then only ticks at or after the same-day post contribute, and the result equals the median of those ages; the empty day contributes nothing instead of a 24-hour age.|
|`Metrics_DecisionsChanged_CountsNonWent`|Unit|FR-015|Given seven `DecisionReported` events: four `Went`, two `DidNotGo`, one `WentLater`. When computed. Then changed = 3 of 7 (43%) and the raw counts are `{Went: 4, DidNotGo: 2, WentLater: 1}`.|
|`Metrics_OfficePostDays_DividesByWeekdays`|Unit|FR-015|Given a Monday-start week and an office with posts on Monday, Wednesday and Friday only. When computed. Then office post days = 3 divided by 5 weekdays = 60%.|

### Integration tests

|Test|Kind|FR|Given / When / Then|
|---|---|---|
|`PostStatus_AssignedRep_AppearsOnBoard`|Integration|FR-001|Given a verified rep assigned to a window and no post today. When logged in and one POST to `/Rep/Status/Post` sends `State=Open`. Then one `OfficeStatus` row exists with `Open`, today's `ServiceDate`, UTC `PostedAtUtc`, the rep id only in `PostedByUserId`; `GET /` shows the window with the state and source `Official office · Registrar window rep`.|
|`PostStatus_NoteAndCutoff_ShownOnBoard`|Integration|FR-002|Given the same rep. When posting `Open` with note `System down, back at 2 PM` and `CutoffReached=true`. Then the board card and window details contain that note and the badge `Queue cut-off reached`.|
|`PostStatus_UnassignedWindow_Returns403AndSavesNothing`|Integration|FR-003|Given a rep assigned to window A only. When POSTing `State=Open` for window B. Then the response is 403, `OfficeStatus` count is unchanged, and `/Rep` does not list window B.|
|`PostStatus_InactiveRep_Returns403`|Integration|FR-003|Given a rep logged in while active, then deactivated through the fixture. When POSTing a valid status. Then 403, no `OfficeStatus` row, and `GET /Rep` is also refused.|
|`Board_Anonymous_ShowsAllActiveWindows`|Integration|FR-004|Given three active offices with active windows, one inactive window and one inactive office. When an anonymous client with no cookies GETs `/`. Then all active window names render, neither inactive item appears, and there is no login redirect.|
|`Board_EveryEntryHasSourceAndAge`|Integration|FR-005|Given a fresh official post, a stale post, a window with no post, and an active suspension. When `/` renders. Then every entry carries one of `Official office · …`, `Student-reported`, `Official suspension` plus an age matching the age format, and the suspension banner has its own source and age.|
|`Board_ActiveSuspension_ShowsBannerAboveCards`|Integration|FR-008|Given an active DepEd suspension and fresh `Open` posts. When `/` renders. Then the banner `Official suspension · DepEd` with title, age and source link appears before the cards container, and no card shows an office state of Open or Limited.|
|`Suspensions_NoEditOrDeleteRoutes`|Integration|FR-008|Given an ingested suspension and an admin session. When requesting `/Admin/Suspensions/Edit/{id}` and `/Admin/Suspensions/Delete/{id}` by GET and POST. Then each is 404 or 405, the row is unchanged, and the suspensions index contains no edit or delete links.|
|`QueueReport_Submitted_ShowsOnWindowWithAge`|Integration|FR-009|Given an anonymous client on `/Window/{id}`. When POSTing `Level=Long` with the form token. Then one `QueueReport` exists with today's service date and a 64-character `DeviceHash`; the refreshed page shows `Student-reported`, `Long`, `just now` and `1 report today`.|
|`QueueReport_SecondWithin15Min_Rejected`|Integration|FR-009|Given a device reported at 09:00. When it reports again at 09:14. Then the second report is refused, the row count is still one, and the TempData message is `You already reported this window in the last 15 minutes.`; a report at 09:16 is accepted.|
|`QueueReport_NoLevelChosen_ShowsHintAndSavesNothing`|Integration|FR-009|Given a report form with no queue level chosen. When submitted. Then no report is saved, the redirect returns to `#report`, and that card shows `Choose how long the queue is, then submit.`|
|`Confirmation_Stored_AgainstWindowAndServiceDay`|Integration|FR-011|Given an anonymous client. When POSTing `Matched=true` to `/Window/{id}/Confirmation`. Then one `Confirmation` row exists for that window and today's `ServiceDate` with the device hash, and the page's reliability text reflects it.|
|`Confirmation_SecondSameDay_Rejected`|Integration|FR-011|Given one confirmation today. When the same device posts again. Then the count stays one and TempData says `You already confirmed this window today.`; a second client (new device) succeeds, and the first device succeeds again after the clock advances to the next service day.|
|`Confirmation_Answered_ShowsChoiceAndDisablesButtons`|Integration|FR-011|Given a device has confirmed today. When it returns to the window. Then its answer is marked, the confirmation buttons are disabled, and `You answered today. You can answer again tomorrow.` is shown.|
|`Decision_Chosen_IsMarkedOnReturn`|Integration|FR-015|Given a device submits a decision today. When it returns to the window. Then its latest choice is marked and the decision buttons remain enabled.|
|`PublicPages_NeverContainRepEmailOrName`|Integration|FR-013|Given a rep user with a real name and email who has posted. When an anonymous client GETs `/`, `/Board/Cards`, `/Window/{id}` and `/Map/Pins`. Then none of the name, email or `PostedByUserId` appears in the HTML or JSON, while the role label does.|
|`Poller_DuplicateItem_InsertedOnce`|Integration|FR-007|Given the PUP fixture RSS with two valid items. When the poller's single pass runs twice. Then exactly two `Suspension` rows exist, keyed by the SHA-256 of their links, and the second pass inserts none.|
|`Poller_SourceFails_LogsAndContinues`|Integration|FR-007|Given the stub serves the PUP fixture and 403 for PCO. When the single pass runs. Then the PUP suspension is inserted, the run completes without throwing, and the log contains `Suspension source PCO News Releases failed: Forbidden`.|
|`MapPins_OnePinPerActiveOffice`|Integration|FR-016|Given three active offices (one with two windows), one inactive office and one inactive window. When GETting `/Map/Pins`. Then the JSON returns exactly three pins with matching ids and coordinates, the inactive items are absent, and the two-window office has both windows on one pin.|
|`MapPins_ActiveSuspension_NoOpenOrLimitedPin`|Integration|FR-017|Given an active suspension and fresh Open posts. When GETting `/Map/Pins`. Then every pin's `worstState` is `Suspended` (purple) and no window entry has `displayState` Open or Limited; the suspension object is populated.|
|`MapPins_PinState_FollowsPrecedence`|Integration|FR-017|Given one office with windows displayed Open and Closed, and another with Unconfirmed and Limited. When GETting `/Map/Pins`. Then the first `worstState` is Open and the second is Limited, following Open > Limited > Closed > Unconfirmed; an all-stale office is Unconfirmed.|
|`MapPins_WindowEntriesCarryFullStatus`|Integration|FR-018|Given a fresh note-bearing post and a queue report. When GETting `/Map/Pins`. Then each window entry has `displayState`, `label`, `source`, `age`, `cutoff`, `note` and a `studentReport` block with level, age and today's count.|
|`WindowDetails_ShowsReportAndConfirmationForms`|Integration|FR-018|Given a window page. When rendered. Then it contains the four queue-report options, the matched/didn't-match confirmation form, the decision form (`Went`, `DidNotGo`, `WentLater`), and an antiforgery token in each form.|
|`AdminPinMove_AppearsOnNextLoad`|Integration|FR-019|Given an admin session and an office at the seed coordinates. When POSTing `/Admin/Offices/{id}/Pin` with 14.598100, 121.011200. Then the office row is updated and the next `/Map/Pins` returns the new coordinates; an out-of-range latitude is rejected and leaves the row unchanged.|

FR-014 has no automated test by design: absence of payment data is a schema and review property, covered by the manual checklist below. FR-015's decision events are also produced by `POST /Window/{id}/Decision`, exercised through the `Metrics_DecisionsChanged_CountsNonWent` unit test plus the metrics page review.

## Manual review checklists

Run these at the end of M7, and again before any pilot. Tick every box; a failure is a bug, not a note.

### FR-013 — no personal names on public pages

- [ ] Search `IskoCheck.Web/Views` and `IskoCheck.Web/ViewModels` for `UserName`, `Email`, `PostedBy`, `DisplayName`; every hit is either an admin/rep-only view or absent, never a public view model.
- [ ] Open `/`, `/Board/Cards`, `/Window/{id}` and `/Map` as an anonymous browser with devtools open; search the DOM for the seeded rep's name and email — no hits.
- [ ] Inspect `/Map/Pins` JSON; no user id, name, email or `PostedByUserId` field.
- [ ] Post a status as a rep, then confirm the public card shows only `Official office · {RoleLabelSnapshot}`.
- [ ] Confirm no staff or student name appears in queue reports, confirmations or the suspension banner.

### FR-014 — no payment data

- [ ] Search `Models/`, `ViewModels/` and `Views/` for `Payment`, `Fee`, `Amount`, `Tuition`, `Card`, `CVV`, `AccountNumber`; no field, form or label accepts payment data.
- [ ] Inspect the generated migration and the database tables; no payment, fee or credential column exists.
- [ ] Confirm no route or JSON payload receives or returns an amount.
- [ ] Confirm the queue-report, confirmation and decision forms collect only their enumerated choices and no free-text personal data.

### Non-functional requirements

- [ ] Every public page (`/`, `/Window/{id}`, `/Map`, `/Account/Login`) at 360 px width has no horizontal scrollbar and no clipped content.
- [ ] On `/Map` at 360 px, every pin is readable (state distinguishable) and tappable, and the popup lists every window without overflow.
- [ ] A rep post made in one browser appears on a second browser showing `/` within 60 seconds without a manual refresh; the same holds for a manually added suspension.
- [ ] From the landing page, a window's sourced status is reachable in one click (office/window card to `/Window/{id}`).
- [ ] A rep posts a status with one submit action from a phone-width viewport.
- [ ] Every displayed entry shows a source label and an age, including stale, no-post and suspended states.
- [ ] Colors match the legend on `/Map` (Open green, Limited amber, Closed red, Unconfirmed grey, Suspended purple).

## Not covered

- Browser end-to-end automation and visual regression: the layout checks are manual this phase.
- Load, soak and tile-provider limits: campus-scale pilot assumptions only.
- Identity lockout timing and password-policy edge cases beyond the inactive-login path.
- Real third-party source availability: poller tests use fixtures, and PCO's 403 is expected and handled.
- Seeded office coordinates: they are unverified and corrected through the admin pin tool (FR-019).
