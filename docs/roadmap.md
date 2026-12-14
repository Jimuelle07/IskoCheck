# Roadmap

M0–M7 are merged into `main`. The milestones below record the build sequence and acceptance checks; current post-M7 delivery and remaining launch work are in [Deployment and data](#deployment-and-data). `M2` needs the `M1` entities, `M3` needs `M2` posts, `M4` and `M5` need `M3`'s resolver, and `M6` needs `M4`'s window forms and status blocks for the FR-018 tests. `M5` is independent of `M4` and `M6`. Names, routes and rules come from [decisions](decisions.md); test names from [testing](testing.md).

```mermaid
flowchart LR
    M0["M0 Scaffold"] --> M1["M1 Data + admin config"]
    M1 --> M2["M2 F-001 rep posting"]
    M2 --> M3["M3 F-002 / F-003 board + real-time"]
    M3 --> M4["M4 F-005 / F-006 reports + confirmations"]
    M3 --> M5["M5 F-004 suspensions"]
    M3 --> M6["M6 F-007 map"]
    M4 --> M6
    M4 --> M7["M7 metrics + reviews"]
    M5 --> M7
    M6 --> M7
```

## M0 Scaffold

**Scope.** Create `IskoCheck.sln` and the two projects; add the packages, the tool manifest and `libman.json`. Wire ASP.NET Core Identity with `ApplicationUser`, the two roles, the custom account views (`/Account/Login`, `/Account/Logout`, `/Account/ChangePassword`, `/Account/AccessDenied`), the mobile-first Bootstrap layout and the `public partial class Program { }` entry-point shim. Configure the PostgreSQL 17 instance and generate the first migration so the seed admin from user-secrets can sign in. `DeviceIdMiddleware` and the `public-post` limiter are registered in the documented pipeline order, even though no anonymous POST exists yet.

**FRs closed.** None directly. This milestone installs the auth and runtime foundation FR-003 and every admin screen depend on.

**Exit check.**
- `dotnet build IskoCheck.sln` succeeds and `dotnet run --project web` serves `/Account/Login` at 360 px width.
- The seed admin logs in and out; a wrong password is refused.
- `dotnet test` runs green (the template test is replaced with a trivial real assertion, not left as `UnitTest1`).
- `libman restore` from `web` repopulates every library in `wwwroot/lib/`, and `**/wwwroot/lib/` is in `.gitignore`.

**Depends on.** Nothing.

## M1 Data and admin configuration

**Scope.** Add every entity and enum from [data-model](data-model.md) — `Office`, `ServiceWindow`, `RepWindowAssignment`, `OfficeStatus`, `QueueReport`, `Confirmation`, `Suspension`, `SystemSettings`, `UsageEvent` — with their indexes and unique constraints. Replace M0's disposable scaffolding migration with the committed `InitialCreate` covering Identity and the domain model together (drop the M0 database to regenerate; it holds nothing worth keeping). Extend `DbSeeder`: seed `SystemSettings`, seed the two offices and four windows in Development, and keep the seed-admin behaviour and warning text. Build `ClockService`, the Admin area (`Offices`, `Windows`, `Users`, `Settings`) and server-side role checks. Rep account creation sets the initial password and role; assignment writes `RepWindowAssignment`; deactivation sets `IsActive=false`.

**FRs closed.** None directly; this milestone is the enabler for FR-003, FR-013 and FR-019.

**Exit check.**
- `dotnet ef database update --project web -- --environment Development` applies `InitialCreate` from empty; the seeded offices and windows appear on `/Admin/Offices` and `/Admin/Windows`.
- The admin creates a rep, assigns one window, and that rep can sign in; deactivating the rep makes the next login fail.
- Staleness threshold (30–720 minutes) and service-hours edits persist and reload.
- No route in `/Admin` or `/Rep` is reachable anonymously (redirect to login) or by a rep (403).
- The integration fixture drops and re-migrates `IskoCheck_Test` and boots; `dotnet test` is green.

**Depends on.** M0.

## M2 F-001 — office status posting

**Scope.** Build `Areas/Rep` with `StatusController.Index` (assigned windows and one form each) and `StatusController.Post`. The POST re-checks role `OfficeRep`, `IsActive` and `RepWindowAssignment` server-side before appending an `OfficeStatus` with state, optional note of 140 characters, cut-off flag, `PostedAtUtc`, `ServiceDate` from `ClockService` and `RoleLabelSnapshot`. Add antiforgery tokens throughout. Render a minimal board card for the window so the public effect is observable; M3 replaces it with the resolved card. No edit or delete path for posts.

**FRs closed.** FR-001, FR-002, FR-003.

**Exit check.**
- `PostStatus_AssignedRep_AppearsOnBoard`, `PostStatus_NoteAndCutoff_ShownOnBoard`, `PostStatus_UnassignedWindow_Returns403AndSavesNothing` and `PostStatus_InactiveRep_Returns403` pass.
- Manually: a rep posts `Open` with a note and cut-off flag from a 360 px browser in one submit; the card shows both; a rep cannot see or post another office's window.
- `dotnet test` is green.

**Depends on.** M1.

## M3 F-002 and F-003 — public board, resolution, real-time

**Scope.** Implement `StatusResolver` with all four rules and the separate student-report block, including the full age format and the suspension rule. Build `BoardController.Index`, `BoardController.Cards` and `BoardController.Office` with the suspension banner, `Queue cut-off reached`, `Unconfirmed today`, `Last official post {age} ago` and `No official post yet`. Every active office appears collapsed by default, with window counts and state summaries; cards load on expansion. Add `StatusHub` at `/hubs/status`, broadcast `windowUpdated(int serviceWindowId)` after a single-window status save, and refresh through `status-refresh.js` with a 5-minute connected backstop and 60-second disconnected fallback. Log `BoardViewed`.

**FRs closed.** FR-004, FR-005, FR-006. The resolver's suspension rule lands here because the rule set is one unit, but FR-008 is not closed until a real suspension can arrive (M5).

**Exit check.**
- `Board_Anonymous_ShowsAllActiveWindows`, `Board_EveryEntryHasSourceAndAge`, `Resolve_PostOlderThanThreshold_ReturnsUnconfirmed`, `Resolve_PreviousDayPost_ReturnsUnconfirmed` and `Resolve_FreshPost_ShowsStateWithRoleLabel` pass; `Resolve_ActiveSuspension_NeverOpenOrLimited` passes with a fixture-inserted suspension.
- Manually: a post in one browser appears on a second browser showing `/` within 60 seconds without a refresh; time-based staleness appears on the next backstop refresh after cache expiry (up to 60 seconds).
- `dotnet test` is green.

**Depends on.** M2.

## M4 F-005 and F-006 — queue reports, confirmations, reliability, decision prompt

**Scope.** Build `WindowController.Details`, `QueueReport`, `Confirmation` and `Decision` with the anonymous forms, `public-post` rate limit policy, `DeviceIdMiddleware` cookie, `DeviceHash`, the per-window 15-minute and per-service-day limits, and the exact TempData messages. Implement the reliability calculation and render its text per office, plus the decision form with `Went`, `DidNotGo` and `WentLater`. Broadcast `windowUpdated` after a queue report so the board and window cards refresh. Keep student content in its own labelled block. (The reliability indicator was later removed at the owner's request, Dec 2026; confirmations are still recorded.)

**FRs closed.** FR-009, FR-010, FR-011, FR-012.

**Exit check.**
- `QueueReport_Submitted_ShowsOnWindowWithAge`, `QueueReport_SecondWithin15Min_Rejected`, `Confirmation_Stored_AgainstWindowAndServiceDay`, `Confirmation_SecondSameDay_Rejected`, `Resolve_StudentReport_SeparateFromOfficialState`, `Reliability_UnderFiveConfirmations_ShowsNotEnough` and `Reliability_NewConfirmation_UpdatesPercentage` pass.
- Manually: a second report within 15 minutes shows the exact rejection message; a second confirmation the same day does too.
- `dotnet test` is green, including the full board suite from M3.

**Depends on.** M3. Independent of M5. M6 builds on it.

## M5 F-004 — official suspension layer

**Scope.** Implement `SuspensionClassifier` with the configured keyword lists, `SuspensionPollingService` on the 10-minute `PeriodicTimer` plus startup run using `IHttpClientFactory`, per-source failure logging and `ExternalId` deduplication. Add the `Suspensions` configuration section with the PUP, DepEd and PCO sources; record PCO's 403 behaviour and disable it if it persists. Build `/Admin/Suspensions` (list) and `/Admin/Suspensions/Create` (manual, absolute https `SourceUrl`, `Origin=ManualEntry`), with no edit or delete routes. Broadcast `suspensionChanged`; make the banner and all cards flip to `Suspended (official)`.

**FRs closed.** FR-007, FR-008.

**Exit check.**
- `Classifier_PupManilaSuspension_Detected`, `Classifier_DepEdWithoutLevelTerm_NotSuspension`, `Classifier_TomorrowKeyword_SetsNextServiceDay`, `Poller_DuplicateItem_InsertedOnce`, `Poller_SourceFails_LogsAndContinues`, `Board_ActiveSuspension_ShowsBannerAboveCards` and `Suspensions_NoEditOrDeleteRoutes` pass.
- Manually: adding a manual suspension as admin flips every open board to `Suspended (official)` with the banner within 60 seconds; no card shows Open or Limited while it is active; no Edit or Delete control exists in `/Admin/Suspensions`.
- `dotnet test` is green, including M3's resolver and board suites.

**Depends on.** M3. Independent of M4 and M6.

## M6 F-007 — campus map

**Scope.** Build `MapController.Index` and `MapController.Pins`, the Leaflet view with OSM tiles, the always-visible legend, server-side `worstState` in the documented precedence (suspension, then Open > Limited > Closed > Unconfirmed) and pin colours. Group offices sharing coordinates into one marker; popups list their windows with full resolved status and `Details` links to `/Window/{id}`. Offices without confirmed in-campus coordinates have no pin. Lock the map and admin pin tool to the shared campus bounds. Add the admin pin screen `GET/POST /Admin/Offices/{id}/Pin` with a draggable marker. Log `MapViewed`. Make `map.js` follow the board's hub events and connected/disconnected refresh intervals.

**AI rule.** For work that touches or serves M6/M7 items, AI tools are read-only tutors: no code, no commits, pushes or pull requests, and no file edits except requested drafts of protected docs. They explain, review and ask you questions. The actual files and purpose decide scope, not the user's label.

**FRs closed.** FR-016, FR-017, FR-018, FR-019.

**Exit check.**
- `MapPins_OnePinPerActiveOffice`, `MapPins_ActiveSuspension_NoOpenOrLimitedPin`, `MapPins_PinState_FollowsPrecedence`, `MapPins_WindowEntriesCarryFullStatus`, `WindowDetails_ShowsReportAndConfirmationForms` and `AdminPinMove_AppearsOnNextLoad` pass.
- Manually: offices sharing coordinates appear in one marker; unplaced offices have no pin; moving a pin inside campus bounds appears on the next load. At 360 px pins are readable and tappable and the popup lists all windows; during a suspension no pin is green or amber.
- Confirm office locations against campus sources before placing them; unknown building names and coordinates remain unset.
- `dotnet test` is green.

**Depends on.** M3 and M4. Independent of M5.

## M7 Metrics and reviews

**Scope.** Implement `MetricsService` and `/Admin/Metrics?weekStart=yyyy-MM-dd` for the four Monday-start metrics: pre-trip checks, office post days, median status age and decisions changed. Ensure `UsageEvent` rows are written for `BoardViewed`, `MapViewed`, `WindowViewed` and `DecisionReported` without personal data. Then run the FR-013, FR-014 and NFR review checklists in [testing](testing.md#manual-review-checklists) and fix anything they surface. Update this docs set where the implementation forced a detail to change.

**AI rule.** For work that touches or serves M6/M7 items, AI tools are read-only tutors: no code, no commits, pushes or pull requests, and no file edits except requested drafts of protected docs. They explain, review and ask you questions. The actual files and purpose decide scope, not the user's label.

**FRs closed.** FR-015; formally FR-013 and FR-014 (their rules have been enforced since M2, the review closes them).

**Exit check.**
- `Metrics_MedianStatusAge_ExcludesTicksWithoutSameDayPost`, `Metrics_DecisionsChanged_CountsNonWent` and `Metrics_OfficePostDays_DividesByWeekdays` pass.
- Manually: a Monday-start week renders all four metrics from seeded events; changing the week parameter recomputes them; the page is admin-only.
- Every FR-013, FR-014 and NFR checkbox in [testing](testing.md#manual-review-checklists) is ticked, with the second-browser 60-second check repeated for both a post and a suspension.
- The full suite passes (`dotnet test`), every named test in [testing](testing.md) exists, and the [features](features.md) traceability table still has exactly 19 FR rows with these test names.
- `dotnet ef migrations add <Name> --project web --output-dir Data/Migrations -- --environment Development` produces no pending model changes; the committed migrations match the entities.

**Depends on.** M4, M5 and M6 all complete.

## Deployment and data

### Done

- Render free Docker hosting with Neon PostgreSQL, startup migrations and a Vercel rewrite for informal sharing; Render deploys from `main` after CI checks pass.
- D16 published URL **https://iskocheck.onrender.com/** and printable SVG/PNG QR assets in `docs/assets/qr/`. Published links and QR codes bypass Vercel.
- Production directory import from `data/pup-main-offices.json`: 79 offices and 360 windows, with 38 offices placed at 15 OSM building coordinates and 41 unplaced. This is a one-off import, separate from the Development demo seed.
- Collapsed board office headers, on-demand window cards, search and state filters, ETag revalidation and preservation of expanded offices across refreshes.
- Admin status posting at `/Admin/Status`, for all active windows in an office or individual windows; sign-in lands here.
- FR-015 metrics exclude Admin-role posts from office post-day ratios and median status age.

### Still open

See [deployment.md §4](deployment.md#4-when-a-quota-runs-out), [§6](deployment.md#6-load-test-before-launch) and [§7](deployment.md#7-user-setup-for-production-run-once):

- Publish the GitHub Pages status page and link it from printed materials, the student council page and app footer.
- Print and distribute the Render QR codes; publish the Render URL on the status page, student council page and social posts, and keep every published/permanent link on that host.
- Configure 70% usage alerts for Render instance-hours, Vercel CDN Requests and transfer, and Neon CU-hours.
- Run the staging k6 load test against Render, re-measure collapsed-board and per-office payloads, and confirm latency, real-time delivery and projected quotas. Keep Vercel checks to a small proxy smoke test.


## Sequencing notes

- The docs outrank any AI prompt in every milestone.
- A milestone is done only when the whole suite is green, not just its new tests; M7's exit check is the full run.
- M5 may be built in parallel with M4 after M3. M6 starts after M4 because the FR-018 tests render the queue-report and confirmation forms on `/Window/{id}`. Each branch must merge without breaking the others' tests. Only one owner integrates shared files (`Program.cs`, `AppDbContext`, `_Layout.cshtml`, `StatusResolver`) at a time.
- Do not start M2 before the M1 migration and seeder are committed; the rep tests assume the seeded roles and windows.
- A change to a decision in [decisions](decisions.md) that alters a name, route or rule is made before the milestone that consumes it, and the affected docs and test names are updated in the same change.
