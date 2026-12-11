# Local setup

Everything runs local-first on a developer machine against PostgreSQL 17; no cloud service is needed to build, run or test. Production uses Render and Neon, with Vercel for informal sharing only (see [deployment.md](deployment.md)). Follow the after-clone steps below.

## Prerequisites

| Requirement | Check | Notes |
|---|---|---|
| .NET SDK 10.0.x | `dotnet --list-sdks` | Must list a `10.0.x` SDK. The projects target `net10.0`. |
| Git | `git --version` | Clone `Jimuelle07/IskoCheck`. |
| Docker | `docker --version` | Runs the local PostgreSQL 17 database with `postgres:17`. |
| IDE | — | Visual Studio 2026 with the "ASP.NET and web development" workload, or VS Code with the C# Dev Kit extension. |
| SQL client (optional) | — | `psql` or pgAdmin, to inspect the `IskoCheck` database. |

Visual Studio 2022 cannot target `net10.0` (see [dotnet/sdk#51678](https://github.com/dotnet/sdk/issues/51678)); do not use it for this solution.

Start PostgreSQL 17:

```powershell
docker run -d --name iskocheck-pg -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:17
```

For an existing container, use `docker start iskocheck-pg`. Check readiness with:

```powershell
docker exec iskocheck-pg pg_isready -U postgres
```

The [EF Core MVC product catalog lab](guides/ef-core-mvc-sql-server-2025-guide.pdf) and companion [EF Core MVC slides](guides/ef-core-mvc-slides.pdf) use demo names `CatalogContext` / `Product`; this project keeps `AppDbContext`, `DefaultConnection`, `Data/Migrations` and custom Razor views, without adopting code-generator scaffolding. Database-specific guidance is superseded by D13.

### Local connection string

Edit `web/appsettings.Development.json` so it contains:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=IskoCheck;Username=postgres;Password=postgres"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  }
}
```

This file holds only local development credentials. The web project already has a `UserSecretsId`; set `Seed:AdminEmail`, `Seed:AdminPassword` and `Device:Salt` per machine in user-secrets only; see [After clone](#after-clone-everyone).

The `postgres` password is for the local container only. Never commit shared or production credentials; keep overrides in user-secrets or environment variables and use placeholders in shared commands and screenshots. Neon requires TLS (`SSL Mode=Require`).

## After clone (everyone)

Install LibMan once if it is not already available:

```powershell
dotnet tool install -g Microsoft.Web.LibraryManager.Cli
```

### Restore tools and libraries

```powershell
dotnet tool restore
Set-Location web
libman restore
Set-Location ..
```

`libman restore` re-creates `wwwroot/lib/` from `libman.json`. `dotnet tool restore` makes `dotnet ef` available inside the repository.

### User secrets

```powershell
dotnet user-secrets set "Seed:AdminEmail" "admin@iskocheck.local" --project web
dotnet user-secrets set "Seed:AdminPassword" "<StrongPass!1>" --project web
dotnet user-secrets set "Device:Salt" "<random-32-char-string>" --project web
```

- `Seed:AdminEmail` / `Seed:AdminPassword` create the first `Admin` account when no admin exists. Identity's default password policy applies: at least 8 characters with an uppercase letter, a lowercase letter, a digit and a symbol. Once the admin exists, these secrets are no longer needed.
- `Device:Salt` salts the anonymous `DeviceHash`. Any long random string works; keep it stable, because changing it breaks the 15-minute and one-per-day device limits across restarts. In Development a missing salt falls back to `dev-salt` and logs a warning, but set the secret anyway.

If either seed secret is missing and no admin exists, the app still starts but skips admin creation.

### Database

The default is PostgreSQL 17 on `localhost:5432`, with the connection string above. No manual database creation is needed: in Development the app runs `Database.MigrateAsync()` and then `DbSeeder` at startup.

Start the app:

```powershell
dotnet run --project web
```

Open the URL printed in the console, then log in at `/Account/Login` with the seed admin email and password. Admins land on `/Admin/Status` ("Update status"), where they can select an office and update all active windows or an individual window. The database `IskoCheck` is created on first run; Development seeds 2 offices and 4 windows, not the production directory.

Verify persisted data with `docker exec iskocheck-pg psql -U postgres -d IskoCheck -c 'SELECT * FROM "Offices";'`, or connect pgAdmin to `localhost:5432` as `postgres`, database `IskoCheck`. Confirm the seeded offices appear; after saving an office in the admin screen, run the query again to confirm the saved row. For an override, connect to the same server and database that the app uses.

To apply migrations without starting the app:

```powershell
dotnet ef database update --project web -- --environment Development
```

Pass `-- --environment Development` to EF commands so they load Development configuration and user-secrets. Inspect each migration's `Up` and `Down` methods before applying it; the model snapshot in `web/Data/Migrations` is the baseline.

### Connection override

For a different local PostgreSQL installation, override the connection through user-secrets:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=IskoCheck;Username=postgres;Password=<local-password>" --project web
```

User-secrets override `appsettings.Development.json`. Use the host, port and credentials of your local PostgreSQL instance.

### Testing on a phone

The product is mobile web, and the FSD requires a usable layout at 360 px. On the same Wi-Fi as your phone:

```powershell
dotnet run --project web --urls http://0.0.0.0:5080
```

Find your PC's LAN address with `ipconfig` (Windows) or `ip addr` / `ifconfig` (macOS/Linux), then open `http://<PC LAN IP>:5080` on the phone. Accept the Windows Firewall prompt for the private network the first time. Use the `http://` address on the phone: the ASP.NET Core development certificate is trusted only on your machine. For layout checks without a phone, use browser devtools device mode at 360 px width and confirm there is no horizontal scroll.

## Common tasks

| Task | Command |
|---|---|
| Add a migration | `dotnet ef migrations add <Name> --project web --output-dir Data/Migrations -- --environment Development` |
| Apply migrations | `dotnet ef database update --project web -- --environment Development` |
| Reset the database | `dotnet ef database drop --force --project web -- --environment Development`, then `dotnet ef database update --project web -- --environment Development`, then start the app so `DbSeeder` reseeds |
| Run all tests | `dotnet test` |
| Restore tools | `dotnet tool restore` |
| Restore client libraries | `libman restore` (from `web`) |
| Rebuild after a model change | add a migration, then run the app or `dotnet ef database update --project web -- --environment Development` |

Integration tests use a separate PostgreSQL database whose name must end in `_Test` (default `IskoCheck_Test`); they drop and re-migrate it themselves. If `ConnectionStrings__DefaultConnection` is set, it must target this test database, never `IskoCheck` or production. See [testing.md](testing.md) for the override command.

## Troubleshooting

| Symptom | Check / fix |
|---|---|
| Connection timeout / database unavailable | Check `docker ps` and `docker exec iskocheck-pg pg_isready -U postgres`. Start the container with `docker start iskocheck-pg`; verify the mapped host/port matches the connection string. |
| Password authentication failed | Verify the username/password in the connection string matches the PostgreSQL instance. User-secrets override the Development default. |
| TLS connection error | For Neon, use `SSL Mode=Require` and the pooled connection string; the local container does not require TLS. |
| `relation does not exist` | Confirm the app and SQL client target the same `IskoCheck` database; apply migrations with `dotnet ef database update --project web -- --environment Development`. |
| EF tool or scaffolding error | Run `dotnet tool restore`, then `dotnet build`; check the .NET SDK, EF Core packages and `dotnet-ef` are compatible `10.0.x` versions. The guide's scaffolding is a demo, not this project's custom-view workflow. |

**Port already in use.** Pick another URL, for example `dotnet run --project web --urls http://localhost:5081`. To find the holder on Windows, run `netstat -ano | findstr :5080` and then `taskkill /PID <pid> /F`; on macOS or Linux use `lsof -i :5080`.

**HTTPS certificate warnings.** Run `dotnet dev-certs https --trust` once per machine and restart the browser. Phones cannot trust this certificate; use the `http://` URL from the phone testing section.

**Only PUP is polled.** `appsettings.json` contains only the PUP feed. Enter DepEd and Malacañang announcements manually at `/Admin/Suspensions/Create`. DepEd's national/basic-ed feed is not PUP-specific; PCO returned 403 with an access challenge and its article selector could not be verified. See [D5](decisions.md#d5-suspension-auto-poll-every-10-minutes-plus-add-only-manual-entry).

**No admin account after startup.** If no admin exists, set both seed user-secrets (`dotnet user-secrets set ... --project web`) and restart. Missing seed secrets do not stop startup and are not needed once an admin exists.

**No offices or windows appear after first run.** Seeding only runs in Development and only when the tables are empty. Check that `ASPNETCORE_ENVIRONMENT` is `Development`, then reset the database and run again.

**Bootstrap, jQuery, Leaflet or SignalR files are missing (unstyled pages).** Run `libman restore` from `web`. If `libman` itself is not found, install it with `dotnet tool install -g Microsoft.Web.LibraryManager.Cli` and reopen the terminal.

**Visual Studio 2022 refuses to load the projects.** It cannot target `net10.0` (see [dotnet/sdk#51678](https://github.com/dotnet/sdk/issues/51678)). Use Visual Studio 2026 or VS Code with C# Dev Kit.

## Next step

Use `/Admin/Status` to post statuses and `/Admin/Offices` to manage offices and locations. See [testing.md](testing.md) for verification and [data-model.md](data-model.md) for the schema.
