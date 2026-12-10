# IskoCheck
IskoCheck is a real-time campus status board that lets PUP Sta. Mesa students check whether Registrar and Cashier windows are open, capped, or backed up before leaving home, saving hours of commuting and wasted fare.

## Docs

Technical docs (ASP.NET Core MVC, .NET 10, PostgreSQL 17; Render, Vercel and Neon hosting) start at [docs/README.md](docs/README.md):

- [Decisions](docs/decisions.md)
- [Architecture](docs/architecture.md)
- [Data model](docs/data-model.md)
- [Features](docs/features.md)
- [Setup](docs/setup.md)
- [Testing](docs/testing.md)
- [Roadmap](docs/roadmap.md)
- [FSD v0.2 (approved)](docs/idea/IskoCheck_FSD_v0.2.pdf)
- [AI policy](docs/ai-policy.md)
- [Contributing](CONTRIBUTING.md)

Reference guides: [EF Core MVC product catalog lab](docs/guides/ef-core-mvc-sql-server-2025-guide.pdf) and [EF Core MVC slides](docs/guides/ef-core-mvc-slides.pdf). Database-specific guidance is superseded by D13.

## Quick start

With the prerequisites from [docs/setup.md](docs/setup.md) installed (.NET 10 SDK and Docker for PostgreSQL 17):

```
git clone https://github.com/Jimuelle07/IskoCheck.git && cd IskoCheck
dotnet tool restore
cd web && libman restore && cd ..
dotnet user-secrets set "Seed:AdminEmail" "admin@iskocheck.local" --project web
dotnet user-secrets set "Seed:AdminPassword" "IskoCheck-Demo1!" --project web
dotnet user-secrets set "Device:Salt" "<random-32-char-string>" --project web
```

Before running the app, start PostgreSQL:

```powershell
docker run -d --name iskocheck-pg -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:17
```

The default local connection string is `Host=localhost;Port=5432;Database=IskoCheck;Username=postgres;Password=postgres`.

Then run the app from the repository root:

```
dotnet run --project web
```

Run the tests with `dotnet test`. Integration tests use the `IskoCheck_Test` database on the same instance.

Migrations and seed data apply automatically in Development. Database configuration and troubleshooting are in [docs/setup.md](docs/setup.md).

### Demo admin login (local only)

With the secrets above, the first Development run seeds this admin account. Sign in at `/Account/Login`:

| Email | Password |
|---|---|
| `admin@iskocheck.local` | `IskoCheck-Demo1!` |

These are fake, local-only credentials for trying the app. Never use them on a shared or deployed instance.

## Using AI tools

AI is a tutor, not an author. See the [AI policy](docs/ai-policy.md).
