# Local setup

Everything runs local-first on a developer machine against SQL Server 2025 (17.x); no cloud service is needed to build, run or test. Hosting remains a later decision (see [decisions.md](decisions.md), D2). Follow the first-time scaffold once per repository, then the after-clone steps on every machine.

For what gets built in which order, see [roadmap.md](roadmap.md). M0 ends when the app runs and the seed admin can log in.

## Prerequisites

| Requirement | Check | Notes |
|---|---|---|
| .NET SDK 10.0.x | `dotnet --list-sdks` | Must list a `10.0.x` SDK. The projects target `net10.0`. |
| Git | `git --version` | Clone `Jimuelle07/IskoCheck`. |
| SQL Server 2025 Express (`SQLEXPRESS`) | `Get-Service 'MSSQL$SQLEXPRESS'` | Install with the SQL Server 2025 Express installer; choose Windows authentication and keep the default instance name `SQLEXPRESS`. |
| Docker (alternative) | `docker --version` | For macOS/Linux or no Windows installation; use `mcr.microsoft.com/mssql/server:2025-latest`. |
| IDE | — | Visual Studio 2026 with the "ASP.NET and web development" workload, or VS Code with the C# Dev Kit extension. |
| SQL client (optional) | — | SQL Server Management Studio or Azure Data Studio, to inspect the `IskoCheck` database. |

Visual Studio 2022 cannot target `net10.0` (see [dotnet/sdk#51678](https://github.com/dotnet/sdk/issues/51678)); do not use it for this solution.

Check that the SQL Server service is running:

```powershell
Get-Service 'MSSQL$SQLEXPRESS'
```

If it is stopped, open an elevated PowerShell and start it, or start **SQL Server (SQLEXPRESS)** in the Services app or SQL Server Configuration Manager:

```powershell
Start-Service 'MSSQL$SQLEXPRESS'
```

Verify the engine with `sqlcmd` (install the SQL Server command-line tools if needed):

```powershell
sqlcmd -S localhost\SQLEXPRESS -E -C -Q "SELECT @@VERSION"
```

The result must identify SQL Server 2025, version `17.x`. For the full lab walkthrough, see the [SQL Server 2025 guide](guides/ef-core-mvc-sql-server-2025-guide.pdf) and the companion [EF Core MVC slides](guides/ef-core-mvc-slides.pdf). Their `CatalogContext` / `Product` names are demo names; this project keeps `AppDbContext`, `DefaultConnection`, `Data/Migrations` and custom Razor views, without adopting code-generator scaffolding.

## First-time scaffold (one teammate, once)

Run from the repository root. These commands create the solution that the rest of the docs assume; commit the result before anyone else clones.

### Solution and projects

```powershell
dotnet new sln -n IskoCheck --format sln
dotnet new mvc -n IskoCheck.Web -o src/IskoCheck.Web --auth None
dotnet new xunit -n IskoCheck.Tests -o tests/IskoCheck.Tests
dotnet sln IskoCheck.sln add src/IskoCheck.Web src/IskoCheck.Tests
dotnet add tests/IskoCheck.Tests reference src/IskoCheck.Web
```

`--format sln` is required: `dotnet new sln` defaults to `slnx` on this SDK, and the team uses the classic `IskoCheck.sln`. `--auth None` keeps the account screens custom MVC views instead of the Identity UI package.

### NuGet packages

Web project:

```powershell
dotnet add src/IskoCheck.Web package Microsoft.EntityFrameworkCore.SqlServer
dotnet add src/IskoCheck.Web package Microsoft.EntityFrameworkCore.Design
dotnet add src/IskoCheck.Web package Microsoft.AspNetCore.Identity.EntityFrameworkCore
dotnet add src/IskoCheck.Web package System.ServiceModel.Syndication
dotnet add src/IskoCheck.Web package AngleSharp
```

Test project:

```powershell
dotnet add tests/IskoCheck.Tests package Microsoft.AspNetCore.Mvc.Testing
dotnet add tests/IskoCheck.Tests package Microsoft.EntityFrameworkCore.SqlServer
dotnet add tests/IskoCheck.Tests package Microsoft.Extensions.TimeProvider.Testing
```

The EF Core, Identity and ASP.NET Core packages must resolve to `10.0.x`; `AngleSharp` and `Microsoft.Extensions.TimeProvider.Testing` take the latest stable. Accept the versions written to the `.csproj` files and commit them.

### Local tools

```powershell
dotnet new tool-manifest
dotnet tool install dotnet-ef
dotnet tool install -g Microsoft.Web.LibraryManager.Cli
```

`dotnet new tool-manifest` writes `.config/dotnet-tools.json`; commit it, so `dotnet tool restore` brings `dotnet-ef` back on every clone. `dotnet-ef` must match the `10.0.x` runtime; if the tool resolves to a newer major version, pin it with `dotnet tool install dotnet-ef --version 10.0.*`.

### Client libraries (LibMan)

Run inside the web project:

```powershell
Set-Location src/IskoCheck.Web
libman init --default-provider jsdelivr
libman install leaflet@1.9.4 --provider jsdelivr --destination wwwroot/lib/leaflet --files dist/leaflet.js dist/leaflet.css "dist/images/*"
libman install "@microsoft/signalr@latest" --provider jsdelivr --destination wwwroot/lib/signalr --files dist/browser/signalr.min.js
Set-Location ../..
```

This writes `src/IskoCheck.Web/libman.json` and installs into `wwwroot/lib/`. Also add Bootstrap 5, jQuery and jQuery validation to `libman.json` (see [D12](decisions.md#d12-libman-for-client-libraries-not-npm)) instead of committing the template's copies. Do not commit `wwwroot/lib/`; add it to `.gitignore`:

```powershell
Add-Content .gitignore "src/IskoCheck.Web/wwwroot/lib/"
```

On macOS or Linux, use `echo 'src/IskoCheck.Web/wwwroot/lib/' >> .gitignore` instead.

### Folders

Create the layout described in [architecture.md](architecture.md):

```powershell
$dirs = @(
  "src/IskoCheck.Web/Controllers",
  "src/IskoCheck.Web/Areas/Admin/Controllers",
  "src/IskoCheck.Web/Areas/Admin/Views",
  "src/IskoCheck.Web/Areas/Rep/Controllers",
  "src/IskoCheck.Web/Areas/Rep/Views",
  "src/IskoCheck.Web/Models",
  "src/IskoCheck.Web/ViewModels",
  "src/IskoCheck.Web/Views",
  "src/IskoCheck.Web/Data/Migrations",
  "src/IskoCheck.Web/Services",
  "src/IskoCheck.Web/Hubs",
  "src/IskoCheck.Web/wwwroot/js"
)
$dirs | ForEach-Object { New-Item -ItemType Directory -Force -Path $_ | Out-Null }
```

macOS or Linux:

```bash
mkdir -p src/IskoCheck.Web/{Controllers,Areas/Admin/{Controllers,Views},Areas/Rep/{Controllers,Views},Models,ViewModels,Views,Data/Migrations,Services,Hubs,wwwroot/js}
```

### Local connection string

Edit `src/IskoCheck.Web/appsettings.Development.json` so it contains:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost\\SQLEXPRESS;Database=IskoCheck;Trusted_Connection=True;MultipleActiveResultSets=true;Encrypt=True;TrustServerCertificate=True"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  }
}
```

This file holds no secrets. Initialize user-secrets once; the generated `UserSecretsId` is stored in the `.csproj` and committed:

```powershell
dotnet user-secrets init --project src/IskoCheck.Web
```

`Seed:AdminEmail`, `Seed:AdminPassword` and `Device:Salt` are set per machine in user-secrets only; see [After clone](#after-clone-everyone).

The doubled backslash is JSON escaping for the named instance. `TrustServerCertificate=True` is only for local instances, including the local Docker alternative. Shared or remote servers must use a trusted certificate and `TrustServerCertificate=False`. Never commit passwords; keep SQL logins in user-secrets and use placeholders in shared commands and screenshots.

### Commit

```powershell
git add .
git commit -m "M0: scaffold solution, projects and client libraries"
git push
```

## After clone (everyone)

### Restore tools and libraries

```powershell
dotnet tool restore
Set-Location src/IskoCheck.Web
libman restore
Set-Location ../..
```

`libman restore` re-creates `wwwroot/lib/` from `libman.json`. `dotnet tool restore` makes `dotnet ef` available inside the repository.

### User secrets

```powershell
dotnet user-secrets set "Seed:AdminEmail" "admin@iskocheck.local" --project src/IskoCheck.Web
dotnet user-secrets set "Seed:AdminPassword" "<StrongPass!1>" --project src/IskoCheck.Web
dotnet user-secrets set "Device:Salt" "<random-32-char-string>" --project src/IskoCheck.Web
```

- `Seed:AdminEmail` / `Seed:AdminPassword` create the first `Admin` account when no admin exists. Identity's default password policy applies: at least 8 characters with an uppercase letter, a lowercase letter, a digit and a symbol.
- `Device:Salt` salts the anonymous `DeviceHash`. Any long random string works; keep it stable, because changing it breaks the 15-minute and one-per-day device limits across restarts. In Development a missing salt falls back to `dev-salt` and logs a warning, but set the secret anyway.

If either seed secret is missing, the app still starts and logs `Seed admin skipped: Seed:AdminEmail/Seed:AdminPassword not set`.

### Database

The default is SQL Server 2025 Express, named instance `SQLEXPRESS`, with Windows authentication and the connection string above. No manual database creation is needed: in Development the app runs `Database.MigrateAsync()` and then `DbSeeder` at startup.

Start the app:

```powershell
dotnet run --project src/IskoCheck.Web
```

Open the URL printed in the console, then log in at `/Account/Login` with the seed admin email and password. The database `IskoCheck` is created on first run.

Verify persisted data in SQL Server Management Studio: connect to `localhost\SQLEXPRESS` with Windows authentication, select the `IskoCheck` database, and run `SELECT * FROM dbo.Offices;`. Confirm the seeded offices appear; after saving an office in the admin screen, run the query again to confirm the saved row. For an override, connect to the same server and database that the app uses.

To apply migrations without starting the app:

```powershell
dotnet ef database update --project src/IskoCheck.Web -- --environment Development
```

Pass `-- --environment Development` to EF commands so they load Development configuration and user-secrets. Inspect each migration's `Up` and `Down` methods before applying it; the model snapshot in `src/IskoCheck.Web/Data/Migrations` is the baseline.

### Developer-edition default instance

If SQL Server 2025 Developer edition is installed as the default instance, override the server through user-secrets:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Database=IskoCheck;Trusted_Connection=True;MultipleActiveResultSets=true;Encrypt=True;TrustServerCertificate=True" --project src/IskoCheck.Web
```

### Docker alternative

For macOS, Linux, or a machine without a Windows SQL Server installation, start SQL Server 2025 in a local container:

```powershell
docker run -e "ACCEPT_EULA=Y" -e "MSSQL_SA_PASSWORD=<StrongPass!1>" -p 1433:1433 --name iskocheck-sql -d mcr.microsoft.com/mssql/server:2025-latest
```

Point the app at it through user-secrets, which override `appsettings.Development.json`:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=IskoCheck;User ID=sa;Password=<StrongPass!1>;Encrypt=True;TrustServerCertificate=True" --project src/IskoCheck.Web
```

`<StrongPass!1>` must satisfy SQL Server's password complexity rules and match in both commands. The container's SA password is a local development secret; never put it in `appsettings.json`.

### Testing on a phone

The product is mobile web, and the FSD requires a usable layout at 360 px. On the same Wi-Fi as your phone:

```powershell
dotnet run --project src/IskoCheck.Web --urls http://0.0.0.0:5080
```

Find your PC's LAN address with `ipconfig` (Windows) or `ip addr` / `ifconfig` (macOS/Linux), then open `http://<PC LAN IP>:5080` on the phone. Accept the Windows Firewall prompt for the private network the first time. Use the `http://` address on the phone: the ASP.NET Core development certificate is trusted only on your machine. For layout checks without a phone, use browser devtools device mode at 360 px width and confirm there is no horizontal scroll.

## Common tasks

| Task | Command |
|---|---|
| Add a migration | `dotnet ef migrations add <Name> --project src/IskoCheck.Web --output-dir Data/Migrations -- --environment Development` |
| Apply migrations | `dotnet ef database update --project src/IskoCheck.Web -- --environment Development` |
| Reset the database | `dotnet ef database drop --force --project src/IskoCheck.Web -- --environment Development`, then `dotnet ef database update --project src/IskoCheck.Web -- --environment Development`, then start the app so `DbSeeder` reseeds |
| Run all tests | `dotnet test` |
| Restore tools | `dotnet tool restore` |
| Restore client libraries | `libman restore` (from `src/IskoCheck.Web`) |
| Rebuild after a model change | add a migration, then run the app or `dotnet ef database update --project src/IskoCheck.Web -- --environment Development` |

Integration tests use a separate database named `IskoCheck_Test` on the same SQL Server 2025 `SQLEXPRESS` instance; they drop and re-migrate it themselves. See [testing.md](testing.md).

## Troubleshooting

| Symptom | Check / fix |
|---|---|
| Connection timeout / instance stopped or not found | Check `Get-Service 'MSSQL$SQLEXPRESS'`. Start it with `Start-Service 'MSSQL$SQLEXPRESS'` in elevated PowerShell, or use the Services app. Verify `localhost\SQLEXPRESS` with the `sqlcmd` command above; for Docker, check the container is running and the mapped host/port matches the connection string. |
| Login failed | The default uses Windows authentication: confirm the current Windows account can connect and access `IskoCheck`. For Docker, use SQL authentication and verify the login/password in user-secrets matches the container. |
| SQL certificate trust error | For a local instance only, use `Encrypt=True;TrustServerCertificate=True`. For shared or remote servers, install a trusted certificate and use `TrustServerCertificate=False`. |
| `Invalid object name` | Confirm the app and SQL client target the same `IskoCheck` database; apply migrations with `dotnet ef database update --project src/IskoCheck.Web -- --environment Development`. |
| EF tool or scaffolding error | Run `dotnet tool restore`, then `dotnet build`; check the .NET SDK, EF Core packages and `dotnet-ef` are compatible `10.0.x` versions. The guide's scaffolding is a demo, not this project's custom-view workflow. |

**Port already in use.** Pick another URL, for example `dotnet run --project src/IskoCheck.Web --urls http://localhost:5081`. To find the holder on Windows, run `netstat -ano | findstr :5080` and then `taskkill /PID <pid> /F`; on macOS or Linux use `lsof -i :5080`.

**HTTPS certificate warnings.** Run `dotnet dev-certs https --trust` once per machine and restart the browser. Phones cannot trust this certificate; use the `http://` URL from the phone testing section.

**PCO source returns 403.** Expected: `https://pco.gov.ph/news_releases/` blocks scripted requests. The poller logs `Suspension source PCO News Releases failed: {status}` and continues, and the other sources keep working. Add the suspension manually at `/Admin/Suspensions/Create`, or set that source's `Enabled` to `false` in `appsettings.json`. See [features.md](features.md), F-004.

**`Seed admin skipped: Seed:AdminEmail/Seed:AdminPassword not set` in the log.** Set both user-secrets (`dotnet user-secrets set ... --project src/IskoCheck.Web`) and restart the app. The app does not fail; it simply has no admin to log in with.

**No offices or windows appear after first run.** Seeding only runs in Development and only when the tables are empty. Check that `ASPNETCORE_ENVIRONMENT` is `Development`, then reset the database and run again.

**Bootstrap, jQuery, Leaflet or SignalR files are missing (unstyled pages).** Run `libman restore` from `src/IskoCheck.Web`. If `libman` itself is not found, install it with `dotnet tool install -g Microsoft.Web.LibraryManager.Cli` and reopen the terminal.

**Visual Studio 2022 refuses to load the projects.** It cannot target `net10.0` (see [dotnet/sdk#51678](https://github.com/dotnet/sdk/issues/51678)). Use Visual Studio 2026 or VS Code with C# Dev Kit.

## Next step

With the app running and the seed admin logged in, M0 is complete. Continue with M1 in [roadmap.md](roadmap.md): entities, `InitialCreate`, `DbSeeder`, and the admin screens for offices, windows, users and settings. The schema those screens edit is in [data-model.md](data-model.md).
