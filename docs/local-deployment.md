# Run IskoCheck locally with SQL Server

This guide runs IskoCheck on your own Windows PC with **Microsoft SQL Server** (LocalDB or SQL Server Express) and shows the data in **SQL Server Management Studio (SSMS)**. Nothing here touches the hosted site.

IskoCheck supports two databases. PostgreSQL is the default (used by the hosted site and CI, see [setup.md](setup.md)). SQL Server is switched on with one setting, `Database:Provider=SqlServer`, and has its own EF Core Code-First migrations in `web/Data/SqlServerMigrations`.

## 1. Install the tools (once)

| You need | How to check | Where to get it |
|---|---|---|
| .NET 10 SDK | `dotnet --list-sdks` shows a `10.0.x` line | <https://dotnet.microsoft.com/download/dotnet/10.0> |
| SQL Server LocalDB | `sqllocaldb info` lists `MSSQLLocalDB` | Installed by Visual Studio (workload **ASP.NET and web development** or **Data storage and processing**), or pick **LocalDB** in the [SQL Server Express](https://www.microsoft.com/sql-server/sql-server-downloads) installer |
| SSMS | Start menu: **SQL Server Management Studio** | <https://aka.ms/ssmsfullsetup> |
| Visual Studio 2026 *or* VS Code + C# Dev Kit | — | Visual Studio 2022 cannot open `net10.0` projects |
| LibMan CLI | `libman --version` | `dotnet tool install -g Microsoft.Web.LibraryManager.Cli` |

Make sure LocalDB is running:

```powershell
sqllocaldb start MSSQLLocalDB
sqllocaldb info MSSQLLocalDB
```

`State: Running` means it is ready.

## 2. Get the code ready (once)

From the repository root (the folder with `IskoCheck.sln`):

```powershell
dotnet tool restore
cd web
libman restore
cd ..
```

Create the demo admin account secrets (stored on your PC only, never in Git):

```powershell
dotnet user-secrets set "Seed:AdminEmail" "admin@iskocheck.local" --project web
dotnet user-secrets set "Seed:AdminPassword" "IskoCheck-Demo1!" --project web
dotnet user-secrets set "Device:Salt" "<any-long-random-text>" --project web
```

## 3. Run the site on SQL Server

The repository has a ready-made launch profile named **`sqlserver`**. It sets:

| Setting | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` |
| `Database__Provider` | `SqlServer` |
| `ConnectionStrings__DefaultConnection` | `Server=(localdb)\MSSQLLocalDB;Database=IskoCheck_SqlServer;Trusted_Connection=True;TrustServerCertificate=True` |

Pick **one** way to start it.

**Visual Studio:** open `IskoCheck.sln`, choose **sqlserver** in the green Start button's dropdown, press **F5**.

**Command line:**

```powershell
dotnet run --project web --launch-profile sqlserver
```

On the first start the app:

1. creates the database `IskoCheck_SqlServer` and applies the `InitialSqlServer` migration,
2. seeds 2 demo offices with 4 windows, and
3. creates the admin account from your secrets.

Open the address printed in the console (for example `https://localhost:7150`) and sign in at `/Account/Login` with `admin@iskocheck.local` / `IskoCheck-Demo1!`.

> Without the launch profile (for example another shell), set the same three values yourself before `dotnet run`:
>
> ```powershell
> $env:ASPNETCORE_ENVIRONMENT = "Development"
> $env:Database__Provider = "SqlServer"
> $env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=IskoCheck_SqlServer;Trusted_Connection=True;TrustServerCertificate=True"
> dotnet run --project web --no-launch-profile
> ```

## 4. Connect with SSMS

1. Open **SQL Server Management Studio**. The **Connect to Server** window opens.
2. Fill it in:

   | Field | Value |
   |---|---|
   | Server type | Database Engine |
   | Server name | `(localdb)\MSSQLLocalDB` |
   | Authentication | Windows Authentication |
   | Encryption | Optional (or keep Mandatory and tick **Trust server certificate**) |

3. Click **Connect**.
4. In **Object Explorer** expand **Databases → IskoCheck_SqlServer → Tables**. You will see `Offices`, `ServiceWindows`, `OfficeStatuses`, `QueueReports`, the `AspNet*` identity tables and `__EFMigrationsHistory`.
5. Click **New Query** (make sure the database dropdown says `IskoCheck_SqlServer`) and run:

   ```sql
   SELECT Id, Name, Building FROM Offices;
   SELECT Id, OfficeId, Name, IsActive FROM ServiceWindows;
   SELECT MigrationId FROM __EFMigrationsHistory;
   ```

   The last query shows `..._InitialSqlServer`, proving the schema came from EF Core Code-First migrations.

### See your changes live

1. In the site, go to `/Admin/Offices` and create an office (for example "COMP 019 Demo Office").
2. In SSMS run `SELECT Id, Name FROM Offices;` again (**F5**). The new row is there.
3. Edit or delete the office in the site and re-run the query to see the update or removal.
4. Post a status at `/Admin/Status` or submit a queue report from a window page (`/Window/{id}`), then run `SELECT TOP 10 * FROM OfficeStatuses ORDER BY Id DESC;` or `SELECT TOP 10 * FROM QueueReports ORDER BY Id DESC;`.

Times are stored in UTC (`datetime2`); the site shows them in Manila time.

## 5. Everyday tasks

| Task | Command (from the repository root) |
|---|---|
| Run the tests | `dotnet test`, or **Test → Test Explorer → Run All** in Visual Studio (NUnit) |

For SQL Server EF commands, specify `SqlServerAppDbContext` and pass the provider and connection string after `--`. The repository-pinned `dotnet-ef` tool is version 10.0.16.

```powershell
$conn = "Server=(localdb)\MSSQLLocalDB;Database=IskoCheck_SqlServer;Trusted_Connection=True;TrustServerCertificate=True"

# Apply migrations without starting the site
dotnet ef database update --project web --context SqlServerAppDbContext -- --Database:Provider=SqlServer "--ConnectionStrings:DefaultConnection=$conn"

# Reset the SQL Server database; start the site again to re-create and re-seed it
dotnet ef database drop --project web --context SqlServerAppDbContext --force -- --Database:Provider=SqlServer "--ConnectionStrings:DefaultConnection=$conn"

# Add a SQL Server migration
dotnet ef migrations add <Name> --project web --context SqlServerAppDbContext --output-dir Data/SqlServerMigrations -- --Database:Provider=SqlServer "--ConnectionStrings:DefaultConnection=$conn"

# Add the corresponding PostgreSQL migration
dotnet ef migrations add <Name> --project web --context AppDbContext --output-dir Data/Migrations -- --environment Development
```

The test project uses NUnit. Unit tests need no database. Integration tests run against PostgreSQL (`IskoCheck_Test`, see [testing.md](testing.md)), so start PostgreSQL before running the whole suite.

## 6. Using SQL Server Express instead of LocalDB

If your PC has a full SQL Server Express instance (`.\SQLEXPRESS`), change only the server name:

- In `web/Properties/launchSettings.json`, profile `sqlserver`, replace `(localdb)\\MSSQLLocalDB` with `.\\SQLEXPRESS` (JSON needs the double backslash), **or**
- set `$env:ConnectionStrings__DefaultConnection = "Server=.\SQLEXPRESS;Database=IskoCheck_SqlServer;Trusted_Connection=True;TrustServerCertificate=True"` and run with `--no-launch-profile` as shown in step 3.

In SSMS use `.\SQLEXPRESS` as the server name.

## 7. Troubleshooting

| Problem | Fix |
|---|---|
| `A network-related or instance-specific error ... (localdb)\MSSQLLocalDB` | Run `sqllocaldb start MSSQLLocalDB`. If `sqllocaldb info` lists nothing, create it: `sqllocaldb create MSSQLLocalDB -s`. |
| SSMS: `The certificate chain was issued by an authority that is not trusted` | In the Connect window set **Encryption: Optional** or tick **Trust server certificate**. |
| `Database:Provider must be 'Postgres' or 'SqlServer'.` at startup | The provider value is misspelled. Use exactly `SqlServer` (case does not matter). |
| Site starts but connects to PostgreSQL | You started the `http`/`https` profile. Choose **sqlserver**, or set `Database__Provider=SqlServer`. |
| `There is already an object named 'AspNetRoles' in the database` | The connection string points at a database made by something else. Use `Database=IskoCheck_SqlServer` (or another new name). |
| Cannot sign in as admin | The admin is created only when none exists. Check the two `Seed:*` secrets, then reset the database (step 5). |
| Pages look unstyled | Run `libman restore` in `web`. |
| `dotnet ef` not found | Run `dotnet tool restore`. |