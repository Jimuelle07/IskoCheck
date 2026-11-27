# IskoCheck
IskoCheck: is a real-time campus status board that lets PUP Sta. Mesa students check whether Registrar and Cashier windows are open, capped, or backed up before leaving home, saving hours of commuting and wasted fare.

## Docs

Technical docs (ASP.NET Core MVC, .NET 10, SQL Server 2025; local-first) start at [docs/README.md](docs/README.md):

- [Decisions](docs/decisions.md)
- [Architecture](docs/architecture.md)
- [Data model](docs/data-model.md)
- [Features](docs/features.md)
- [Setup](docs/setup.md)
- [Testing](docs/testing.md)
- [Roadmap](docs/roadmap.md)
- [FSD v0.2 (approved)](docs/idea/IskoCheck_FSD_v0.2.pdf)

## Quick start

`src/` does not exist yet; it arrives in roadmap milestone M0 ([docs/roadmap.md](docs/roadmap.md)). Once it does, with the prerequisites from [docs/setup.md](docs/setup.md) installed:

```
git clone https://github.com/Jimuelle07/IskoCheck.git && cd IskoCheck
dotnet tool restore
dotnet user-secrets set "Seed:AdminEmail" "admin@iskocheck.local" --project src/IskoCheck.Web
dotnet user-secrets set "Seed:AdminPassword" "<StrongPass!1>" --project src/IskoCheck.Web
dotnet user-secrets set "Device:Salt" "<random string>" --project src/IskoCheck.Web
dotnet run --project src/IskoCheck.Web
```

Migrations and seed data apply automatically in Development. Client libraries (`libman restore`), the Docker database alternative and troubleshooting are in [docs/setup.md](docs/setup.md).
