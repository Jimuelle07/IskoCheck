# Data model

Persistence for IskoCheck: EF Core code-first on SQL Server, entities in `src/IskoCheck.Web/Models/`, `AppDbContext` and migrations in `src/IskoCheck.Web/Data/`. This page is the schema contract for code, migrations and tests; see [decisions.md](decisions.md) for why these choices were made and [architecture.md](architecture.md) for how the data is read and written.

## Entity diagram

```mermaid
erDiagram
    Office ||--o{ ServiceWindow : "has"
    ServiceWindow ||--o{ OfficeStatus : "receives posts"
    ServiceWindow ||--o{ QueueReport : "receives reports"
    ServiceWindow ||--o{ Confirmation : "receives confirmations"
    ServiceWindow ||--o{ RepWindowAssignment : "is assigned to"
    ServiceWindow |o--o{ UsageEvent : "may be tagged"
    ApplicationUser ||--o{ RepWindowAssignment : "is assigned"
    ApplicationUser ||--o{ OfficeStatus : "posts"

    Office {
        int Id PK
        string Name
        int Kind
        string Building
        decimal Latitude
        decimal Longitude
        bool IsActive
        int SortOrder
    }

    ServiceWindow {
        int Id PK
        int OfficeId FK
        string Name
        string Description
        string RoleLabel
        bool IsActive
        int SortOrder
    }

    RepWindowAssignment {
        string UserId PK
        int ServiceWindowId PK
    }

    OfficeStatus {
        int Id PK
        int ServiceWindowId FK
        int State
        string Note
        bool CutoffReached
        datetime PostedAtUtc
        date ServiceDate
        string PostedByUserId FK
        string RoleLabelSnapshot
    }

    QueueReport {
        int Id PK
        int ServiceWindowId FK
        int Level
        datetime CreatedAtUtc
        date ServiceDate
        string DeviceHash
    }

    Confirmation {
        int Id PK
        int ServiceWindowId FK
        date ServiceDate
        bool Matched
        datetime CreatedAtUtc
        string DeviceHash
    }

    Suspension {
        int Id PK
        int SourceKind
        string SourceUrl
        string Title
        int Type
        datetime StartsAtUtc
        datetime EndsAtUtc
        datetime PublishedAtUtc
        datetime IngestedAtUtc
        int Origin
        string ExternalId
    }

    SystemSettings {
        int Id PK
        int StalenessThresholdMinutes
        time ServiceHoursStart
        time ServiceHoursEnd
    }

    UsageEvent {
        int Id PK
        int Type
        int ServiceWindowId FK
        string Value
        string DeviceHash
        date ServiceDate
        datetime CreatedAtUtc
    }

    ApplicationUser {
        string Id PK
        string UserName
        string Email
        string PasswordHash
        datetimeoffset LockoutEnd
        bool LockoutEnabled
        int AccessFailedCount
        bool IsActive
    }
```

`Suspension` and `SystemSettings` are intentionally unconnected: suspensions are global official artifacts, and the settings table is a single row.

## Tables

Types are the SQL Server types produced by the default EF Core conventions (enums stored as `int`). Enum names, not numbers, appear everywhere else in the docs.

### Office

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `Name` | `nvarchar(120)` | Required, unique |
| `Kind` | `int` | `OfficeKind` |
| `Building` | `nvarchar(120)` | Required |
| `Latitude` | `decimal(9,6)` | Required |
| `Longitude` | `decimal(9,6)` | Required |
| `IsActive` | `bit` | Required; deactivation is soft |
| `SortOrder` | `int` | Required; board ordering |

### ServiceWindow

The class is `ServiceWindow` (not `Window`) to avoid confusion with `System.Windows` and JavaScript's `window`; prose calls it a window.

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `OfficeId` | `int` | FK → `Office.Id` |
| `Name` | `nvarchar(120)` | Required; unique with `OfficeId` |
| `Description` | `nvarchar(300)` | Nullable |
| `RoleLabel` | `nvarchar(60)` | Required; non-identifying label such as `Registrar window rep` |
| `IsActive` | `bit` | Required; deactivation is soft |
| `SortOrder` | `int` | Required |

### RepWindowAssignment

| Column | Type | Constraints |
|---|---|---|
| `UserId` | `nvarchar(450)` | PK part, FK → `ApplicationUser.Id` |
| `ServiceWindowId` | `int` | PK part, FK → `ServiceWindow.Id` |

Composite PK. Assignment is the authorization source for rep posting, together with role `OfficeRep` and `ApplicationUser.IsActive`.

### OfficeStatus

Append-only official state. A rep submit inserts a row; nothing updates or deletes one.

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `ServiceWindowId` | `int` | FK → `ServiceWindow.Id` |
| `State` | `int` | `WindowState` |
| `Note` | `nvarchar(140)` | Nullable |
| `CutoffReached` | `bit` | Required |
| `PostedAtUtc` | `datetime2` | UTC |
| `ServiceDate` | `date` | Manila service day, computed on write |
| `PostedByUserId` | `nvarchar(450)` | FK → `ApplicationUser.Id`; internal audit only |
| `RoleLabelSnapshot` | `nvarchar(60)` | Copy of `ServiceWindow.RoleLabel` at post time |

### QueueReport

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `ServiceWindowId` | `int` | FK → `ServiceWindow.Id` |
| `Level` | `int` | `QueueLevel` |
| `CreatedAtUtc` | `datetime2` | UTC |
| `ServiceDate` | `date` | Manila service day |
| `DeviceHash` | `char(64)` | Hex SHA-256; no raw cookie, no IP |

Rate rule: one per window per device per 15 minutes, enforced before insert.

### Confirmation

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `ServiceWindowId` | `int` | FK → `ServiceWindow.Id` |
| `ServiceDate` | `date` | Manila service day |
| `Matched` | `bit` | Required |
| `CreatedAtUtc` | `datetime2` | UTC |
| `DeviceHash` | `char(64)` | Hex SHA-256 |

Unique `(ServiceWindowId, ServiceDate, DeviceHash)` — one confirmation per window per device per service day. Reliability aggregates these per office over 30 service days.

### Suspension

Add-only official suspension record.

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `SourceKind` | `int` | `SuspensionSource` |
| `SourceUrl` | `nvarchar(500)` | Required; absolute https |
| `Title` | `nvarchar(300)` | Required |
| `Type` | `int` | `SuspensionType` |
| `StartsAtUtc` | `datetime2` | UTC; start of the effective Manila day |
| `EndsAtUtc` | `datetime2` | UTC; end of that day |
| `PublishedAtUtc` | `datetime2` | UTC; source publish time |
| `IngestedAtUtc` | `datetime2` | UTC |
| `Origin` | `int` | `SuspensionOrigin` |
| `ExternalId` | `nvarchar(128)` | Unique; SHA-256 of item link or manual `SourceUrl` |

### SystemSettings

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int` | PK, always `1` |
| `StalenessThresholdMinutes` | `int` | Default `240`; admin range 30–720 |
| `ServiceHoursStart` | `time` | Default `08:00` |
| `ServiceHoursEnd` | `time` | Default `17:00` |

### UsageEvent

| Column | Type | Constraints |
|---|---|---|
| `Id` | `int identity` | PK |
| `Type` | `int` | `UsageEventType` |
| `ServiceWindowId` | `int` | Nullable FK → `ServiceWindow.Id` |
| `Value` | `nvarchar(20)` | Nullable; `Went`, `DidNotGo`, `WentLater` for `DecisionReported` |
| `DeviceHash` | `char(64)` | Hex SHA-256 |
| `ServiceDate` | `date` | Manila service day |
| `CreatedAtUtc` | `datetime2` | UTC |

### ApplicationUser (Identity)

`ApplicationUser : IdentityUser` adds `IsActive`; the remaining columns come from the Identity schema.

| Column | Type | Constraints |
|---|---|---|
| `Id` | `nvarchar(450)` | PK |
| `UserName` | `nvarchar(256)` | Unique |
| `NormalizedUserName` | `nvarchar(256)` | Unique |
| `Email` | `nvarchar(256)` | Unique |
| `NormalizedEmail` | `nvarchar(256)` | Indexed |
| `PasswordHash` | `nvarchar(max)` | Nullable |
| `LockoutEnd` | `datetimeoffset` | Nullable; failed-login lockout |
| `LockoutEnabled` | `bit` | Required |
| `AccessFailedCount` | `int` | Required |
| `IsActive` | `bit` | Required; inactive users are refused at login |

Identity also creates `AspNetRoles` and `AspNetUserRoles`; role names are exactly `Admin` and `OfficeRep`.

## Enums

| Enum | Values | Used by |
|---|---|---|
| `OfficeKind` | `Registrar`, `Cashier`, `Other` | `Office.Kind` |
| `WindowState` | `Open`, `Limited`, `Closed` | `OfficeStatus.State` |
| `QueueLevel` | `Short`, `Moderate`, `Long`, `NotMoving` | `QueueReport.Level` |
| `SuspensionSource` | `Pup`, `DepEd`, `Malacanang` | `Suspension.SourceKind` |
| `SuspensionType` | `Classes`, `Work`, `ClassesAndWork` | `Suspension.Type` |
| `SuspensionOrigin` | `AutoIngested`, `ManualEntry` | `Suspension.Origin` |
| `UsageEventType` | `BoardViewed`, `MapViewed`, `WindowViewed`, `DecisionReported` | `UsageEvent.Type` |

`DisplayState` (`Open`, `Limited`, `Closed`, `Unconfirmed`, `Suspended`) exists only on view models produced by `StatusResolver`. It is never stored: the database keeps the official `WindowState` and the resolver derives what the public sees.

## Indexes and uniqueness

| Table | Index | Purpose |
|---|---|---|
| `Office` | Unique `Name` | No duplicate offices |
| `ServiceWindow` | Unique `(OfficeId, Name)` | Window names unique inside an office |
| `RepWindowAssignment` | PK `(UserId, ServiceWindowId)` | One assignment row per pair |
| `OfficeStatus` | `(ServiceWindowId, PostedAtUtc DESC)` | Latest-post lookup on every board and detail request |
| `QueueReport` | `(ServiceWindowId, CreatedAtUtc DESC)` | Latest report plus 15-minute rate check |
| `Confirmation` | Unique `(ServiceWindowId, ServiceDate, DeviceHash)` | One confirmation per device per window per day; backs the 30-day reliability query |
| `Suspension` | Unique `ExternalId` | Duplicate ingest is skipped |
| `UsageEvent` | `(Type, ServiceDate)` | Weekly metrics aggregation |

## Rules

- **Append-only `OfficeStatus`.** No update or delete path. `RoleLabelSnapshot` is copied at insert so the public source label never changes retroactively.
- **Add-only `Suspension`.** The app exposes no edit or delete route for suspensions, for ingested and manual rows alike (FSD v0.2 (approved), FR-008). Duplicate links are rejected by `ExternalId`.
- **Single settings row.** `SystemSettings` has exactly one row with `Id = 1`, seeded by `DbSeeder` with staleness `240` minutes and service hours `08:00`–`17:00`.
- **No payment data.** No entity has a fee, amount, receipt, credential or payment field (FR-014, BR-02).
- **No names on public pages.** `PostedByUserId` and every `ApplicationUser` column are internal; public view models carry the role label snapshot and never a user name or email (FR-013, BR-04).
- **Time.** Every timestamp is UTC in `datetime2`. `ServiceDate` is the calendar date in `Asia/Manila`, computed from `ClockService` when the row is written; a status is valid only for its own service day (BR-05). Code reads `TimeProvider`, never `DateTime.Now`.
- **Device identity.** `DeviceHash` is the hex SHA-256 of the `ic_did` cookie plus `Device:Salt`. The raw cookie value and IP addresses are never stored or logged (D8).
- **Soft deactivation.** `Office.IsActive`, `ServiceWindow.IsActive` and `ApplicationUser.IsActive` hide or disable records; rows are not deleted, so history and metrics stay intact.
- **Delete policy.** The app deletes nothing. A developer resets local data with `dotnet ef database drop --force` and `dotnet ef database update` as described in [setup.md](setup.md).

## Seed data

`DbSeeder` runs after `Database.MigrateAsync()` in Development.

- **Admin.** If no user holds the `Admin` role, one is created from user-secrets `Seed:AdminEmail` and `Seed:AdminPassword`. If either secret is missing, seeding is skipped and the app logs the warning `Seed admin skipped: Seed:AdminEmail/Seed:AdminPassword not set` and continues.
- **Offices (Development only, when none exist).** Coordinates are near PUP Sta. Mesa (lat `14.5979`, lng `121.0108`) and are **unverified**; the team must move them with the admin pin tool (FR-019).
  - `Office of the University Registrar`, `OfficeKind.Registrar`, windows `Window 1 – Records Request` and `Window 2 – Certification & Dry Seal`, RoleLabel `Registrar window rep`.
  - `Office of the University Cashier`, `OfficeKind.Cashier`, windows `Window 1 – Payments Assessment` and `Window 2 – Clearance`, RoleLabel `Cashier window rep`.
- **Settings.** The single `SystemSettings` row described above.

Seeding is idempotent: it never overwrites an existing admin, office, window or settings row.
