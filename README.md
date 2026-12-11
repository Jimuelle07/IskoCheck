# IskoCheck
IskoCheck is a real-time status board for all PUP Main Campus offices. Students can check service-window status before travelling, browse the campus map and share queue reports; office representatives and admins can post status updates.

**Live:** https://iskocheck.onrender.com/ — the published URL and QR destination ([D16](docs/decisions.md#d16-published-links-and-qr-codes-point-to-render-not-the-vercel-proxy)). The vercel.app proxy is for informal sharing only.

## Docs

Technical docs (ASP.NET Core MVC, .NET 10, PostgreSQL 17; Render, Vercel and Neon hosting) start at [docs/README.md](docs/README.md):

- [Decisions](docs/decisions.md)
- [Architecture](docs/architecture.md)
- [Data model](docs/data-model.md)
- [Features](docs/features.md)
- [Setup](docs/setup.md)
- [Testing](docs/testing.md)
- [Roadmap](docs/roadmap.md)
- [Deployment](docs/deployment.md)
- [FSD v0.2 (approved)](docs/idea/IskoCheck_FSD_v0.2.pdf)
- [AI policy](docs/ai-policy.md)
- [Contributing](CONTRIBUTING.md)

Reference guides: [EF Core MVC product catalog lab](docs/guides/ef-core-mvc-sql-server-2025-guide.pdf) and [EF Core MVC slides](docs/guides/ef-core-mvc-slides.pdf). Database-specific guidance is superseded by D13.

## Quick start

With the prerequisites from [docs/setup.md](docs/setup.md) installed (.NET 10 SDK, Git, Docker for PostgreSQL 17 and the LibMan CLI):

```
git clone https://github.com/Jimuelle07/IskoCheck.git && cd IskoCheck
dotnet tool restore
cd web && libman restore && cd ..
dotnet user-secrets set "Seed:AdminEmail" "admin@iskocheck.local" --project web
dotnet user-secrets set "Seed:AdminPassword" "IskoCheck-Demo1!" --project web
dotnet user-secrets set "Device:Salt" "<random-32-char-string>" --project web
```

If `libman` is not installed, run `dotnet tool install -g Microsoft.Web.LibraryManager.Cli` before restoring client libraries.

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

In Development, startup applies migrations and seeds two demo offices with four windows when the offices table is empty. The admin account is created from the seed secrets only when no admin exists. Production directory data is imported separately, not app-seeded. Database configuration and troubleshooting are in [docs/setup.md](docs/setup.md).

### Demo admin login (local only)

With the secrets above, the first Development run seeds this admin account. Sign in at `/Account/Login`:

| Email | Password |
|---|---|
| `admin@iskocheck.local` | `IskoCheck-Demo1!` |

These are fake, local-only credentials for trying the app. Never use them on a shared or deployed instance.

## Using AI tools

AI is a tutor, not an author. See the [AI policy](docs/ai-policy.md).
