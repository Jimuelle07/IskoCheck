# Roadmap

Build order for IskoCheck from an empty repository to the M7 exit review. Each milestone is a working slice: it leaves `main` buildable, the existing tests green and the app usable for what has been built so far. Milestones are sequential unless noted: `M2` needs the `M1` entities, `M3` needs `M2` posts, `M4` and `M5` need `M3`'s resolver, and `M6` needs `M4`'s window forms and status blocks for the FR-018 tests. `M5` is independent of `M4` and `M6`. Names, routes and rules come from [decisions](decisions.md); test names from [testing](testing.md).

```mermaid
flowchart LR
    M0["M0 Scaffold"] --> M1["M1 Data + admin config"]
    M1 --> M2["M2 F-001 rep posting"]
    M2 --> M3["M3 F-002 / F-003 board + real-time"]
    M3 --> M4["M4 F-005 / F-006 reports + reliability"]
    M3 --> M5["M5 F-004 suspensions"]
    M3 --> M6["M6 F-007 map"]
    M4 --> M6
    M4 --> M7["M7 metrics + reviews"]
    M5 --> M7
    M6 --> M7
```

## M0 Scaffold

**Scope.** Create `IskoCheck.sln` and the two projects exactly as [setup](setup.md#first-time-scaffold-one-teammate-once) describes; add the packages, the tool manifest and `libman.json`. Wire ASP.NET Core Identity with `ApplicationUser`, the two roles, the custom account views (`/Account/Login`, `/Account/Logout`, `/Account/ChangePassword`, `/Account/AccessDenied`), the mobile-first Bootstrap layout and the `public partial class Program { }` entry-point shim. Configure the SQL Server 2025 SQLEXPRESS instance and generate the first migration so the seed admin from user-secrets can sign in. `DeviceIdMiddleware` and the `public-post` limiter are registered in the documented pipeline order, even though no anonymous POST exists yet.

**FRs closed.** None directly. This milestone installs the auth and runtime foundation FR-003 and every admin screen depend on.

**Exit check.**
- `dotnet build IskoCheck.sln` succeeds and `dotnet run --project src/IskoCheck.Web` serves `/Account/Login` at 360 px width.
- The seed admin logs in and out; a wrong password is refused.
- `dotnet test` runs green (the template test is replaced with a trivial real assertion, not left as `UnitTest1`).
- `libman restore` from `src/IskoCheck.Web` repopulates `wwwroot/lib/leaflet` and `wwwroot/lib/signalr`, and `src/IskoCheck.Web/wwwroot/lib/` has been added to `.gitignore`.

**Depends on.** Nothing.

## M1 Data and admin configuration

**Scope.** Add every entity and enum from [data-model](data-model.md) — `Office`, `ServiceWindow`, `RepWindowAssignment`, `OfficeStatus`, `QueueReport`, `Confirmation`, `Suspension`, `SystemSettings`, `UsageEvent` — with their indexes and unique constraints. Replace M0's disposable scaffolding migration with the committed `InitialCreate` covering Identity and the domain model together (drop the M0 database to regenerate; it holds nothing worth keeping). Extend `DbSeeder`: seed `SystemSettings`, seed the two offices and four windows in Development, and keep the seed-admin behaviour and warning text. Build `ClockService`, the Admin area (`Offices`, `Windows`, `Users`, `Settings`) and server-side role checks. Rep account creation sets the initial password and role; assignment writes `RepWindowAssignment`; deactivation sets `IsActive=false`.

**FRs closed.** None directly; this milestone is the enabler for FR-003, FR-013 and FR-019.

**Exit check.**
- `dotnet ef database update --project src/IskoCheck.Web -- --environment Development` applies `InitialCreate` from empty; the seeded offices and windows appear on `/Admin/Offices` and `/Admin/Windows`.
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

**Scope.** Implement `StatusResolver` with all four rules and the separate student-report block (the student inputs arrive in M4, so for now the block renders `No recent student reports`), including the full age format and the suspension rule. Build `BoardController.Index` and `BoardController.Cards` with `_Cards`, the suspension banner, `Queue cut-off reached`, `Unconfirmed today`, `Last official post {age} ago` and `No official post yet`. Add `StatusHub` at `/hubs/status`, broadcast `windowUpdated(int serviceWindowId)` after a status save, and ship `board.js` with the debounced refetch and 60-second fallback. Log `BoardViewed`.

**FRs closed.** FR-004, FR-005, FR-006. The resolver's suspension rule lands here because the rule set is one unit, but FR-008 is not closed until a real suspension can arrive (M5).

**Exit check.**
- `Board_Anonymous_ShowsAllActiveWindows`, `Board_EveryEntryHasSourceAndAge`, `Resolve_PostOlderThanThreshold_ReturnsUnconfirmed`, `Resolve_PreviousDayPost_ReturnsUnconfirmed` and `Resolve_FreshPost_ShowsStateWithRoleLabel` pass; `Resolve_ActiveSuspension_NeverOpenOrLimited` passes with a fixture-inserted suspension.
- Manually: a post in one browser appears on a second browser showing `/` within 60 seconds without a refresh; leaving the board idle for over the threshold flips the card to `Unconfirmed today` on the 60-second refetch.
- `dotnet test` is green.

**Depends on.** M2.

## M4 F-005 and F-006 — queue reports, confirmations, reliability, decision prompt

**Scope.** Build `WindowController.Details`, `QueueReport`, `Confirmation` and `Decision` with the anonymous forms, `public-post` rate limit policy, `DeviceIdMiddleware` cookie, `DeviceHash`, the per-window 15-minute and per-service-day limits, and the exact TempData messages. Implement `ReliabilityService` and render its text per office, plus the decision form with `Went`, `DidNotGo` and `WentLater`. Broadcast `windowUpdated` after a queue report so the board and window cards refresh. Keep student content in its own labelled block.

**FRs closed.** FR-009, FR-010, FR-011, FR-012.

**Exit check.**
- `QueueReport_Submitted_ShowsOnWindowWithAge`, `QueueReport_SecondWithin15Min_Rejected`, `Confirmation_Stored_AgainstWindowAndServiceDay`, `Confirmation_SecondSameDay_Rejected`, `Resolve_StudentReport_SeparateFromOfficialState`, `Reliability_UnderFiveConfirmations_ShowsNotEnough` and `Reliability_NewConfirmation_UpdatesPercentage` pass.
- Manually: a second report within 15 minutes shows the exact rejection message; a second confirmation the same day does too; the reliability text reaches the 5-confirmation threshold and then updates.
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

**Scope.** Build `MapController.Index` and `MapController.Pins`, the Leaflet view with OSM tiles, the always-visible legend, server-side `worstState` in the documented precedence (suspension, then Open > Limited > Closed > Unconfirmed) and pin colours. Pins open a popup listing every window with full resolved status and a `Details` link to `/Window/{id}`. Add the admin pin screen `GET/POST /Admin/Offices/{id}/Pin` with a draggable marker. Log `MapViewed`. Make `map.js` follow the same SignalR events and 60-second refetch as the board.

**AI rule.** For work that touches or serves M6/M7 items, AI tools are [read-only tutors](ai-policy.md#m6-and-m7-read-only-tutor-mode): no code, no commits, pushes or pull requests, and no file edits except requested drafts of protected docs under P2. They explain, review and ask you questions. The actual files and purpose decide scope, not the user's label.

**FRs closed.** FR-016, FR-017, FR-018, FR-019.

**Exit check.**
- `MapPins_OnePinPerActiveOffice`, `MapPins_ActiveSuspension_NoOpenOrLimitedPin`, `MapPins_PinState_FollowsPrecedence`, `MapPins_WindowEntriesCarryFullStatus`, `WindowDetails_ShowsReportAndConfirmationForms` and `AdminPinMove_AppearsOnNextLoad` pass.
- Manually: every active office has one pin; moving a pin as admin appears on the next load; at 360 px pins are readable and tappable and the popup lists all windows; during a suspension no pin is green or amber.
- The seeded coordinates are confirmed on the real campus and corrected with the pin tool; the unverified note is removed from the seed data only when that is done.
- `dotnet test` is green.

**Depends on.** M3 and M4. Independent of M5.

## M7 Metrics and reviews

**Scope.** Implement `MetricsService` and `/Admin/Metrics?weekStart=yyyy-MM-dd` for the four Monday-start metrics: pre-trip checks, office post days, median status age and decisions changed. Ensure `UsageEvent` rows are written for `BoardViewed`, `MapViewed`, `WindowViewed` and `DecisionReported` without personal data. Then run the FR-013, FR-014 and NFR review checklists in [testing](testing.md#manual-review-checklists) and fix anything they surface. Update this docs set where the implementation forced a detail to change.

**AI rule.** For work that touches or serves M6/M7 items, AI tools are [read-only tutors](ai-policy.md#m6-and-m7-read-only-tutor-mode): no code, no commits, pushes or pull requests, and no file edits except requested drafts of protected docs under P2. They explain, review and ask you questions. The actual files and purpose decide scope, not the user's label.

**FRs closed.** FR-015; formally FR-013 and FR-014 (their rules have been enforced since M2, the review closes them).

**Exit check.**
- `Metrics_MedianStatusAge_ExcludesTicksWithoutSameDayPost`, `Metrics_DecisionsChanged_CountsNonWent` and `Metrics_OfficePostDays_DividesByWeekdays` pass.
- Manually: a Monday-start week renders all four metrics from seeded events; changing the week parameter recomputes them; the page is admin-only.
- Every FR-013, FR-014 and NFR checkbox in [testing](testing.md#manual-review-checklists) is ticked, with the second-browser 60-second check repeated for both a post and a suspension.
- The full suite passes (`dotnet test`), every named test in [testing](testing.md) exists, and the [features](features.md) traceability table still has exactly 19 FR rows with these test names.
- `dotnet ef migrations add <Name> --project src/IskoCheck.Web --output-dir Data/Migrations -- --environment Development` produces no pending model changes; the committed migrations match the entities.

**Depends on.** M4, M5 and M6 all complete.

## Sequencing notes

- The docs outrank any AI prompt in every milestone ([P1](ai-policy.md#precedence-the-docs-always-win)).
- A milestone is done only when the whole suite is green, not just its new tests; M7's exit check is the full run.
- M5 may be built in parallel with M4 after M3. M6 starts after M4 because the FR-018 tests render the queue-report and confirmation forms on `/Window/{id}`. Each branch must merge without breaking the others' tests. Only one owner integrates shared files (`Program.cs`, `AppDbContext`, `_Layout.cshtml`, `StatusResolver`) at a time.
- Do not start M2 before the M1 migration and seeder are committed; the rep tests assume the seeded roles and windows.
- A change to a decision in [decisions](decisions.md) that alters a name, route or rule is made before the milestone that consumes it, and the affected docs and test names are updated in the same change.
