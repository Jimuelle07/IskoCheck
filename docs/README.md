# IskoCheck technical docs

Technical docs for IskoCheck, an ASP.NET Core MVC app (.NET 10, PostgreSQL 17) that implements [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf). Development and tests run locally; production uses Render, Vercel and Neon. Published links and QR codes use https://iskocheck.onrender.com/; Vercel is for informal sharing only.

## Documents

| Doc | What it covers |
|---|---|
| [architecture.md](architecture.md) | Stack, solution layout, request flow, services, real-time, security, configuration keys. |
| [data-model.md](data-model.md) | Entities, enums, indexes, optional office locations, data rules and development seed data. |
| [features.md](features.md) | F-001…F-007 and the built-in rules: behaviour, routes, UI strings, edge cases; FR traceability. |
| [setup.md](setup.md) | Local setup: prerequisites, after-clone steps, common tasks, phone testing and troubleshooting. |
| [local-deployment.md](local-deployment.md) | Run the site locally on SQL Server (LocalDB/Express) and inspect the data in SSMS. |
| [testing.md](testing.md) | Test strategy, named tests mapped to FRs, manual review checklists. |
| [roadmap.md](roadmap.md) | Completed build milestones M0–M7, post-M7 deployment and data work, and remaining launch tasks. |
| [deployment.md](deployment.md) | Render, Vercel and Neon hosting; D16 published URL and QR assets; quotas, release runbook and remaining launch checks. |
| [ai-policy.md](ai-policy.md) | AI usage policy (intentionally empty). |
| [guides/](guides/) | EF Core MVC product catalog lab and slides (PDF reference material). |

## Contributing

Branch model, pull request rules and the daily git flow are in [CONTRIBUTING.md](../CONTRIBUTING.md).

## Reading order

1. [architecture.md](architecture.md)
2. [data-model.md](data-model.md)
3. [features.md](features.md)
4. [setup.md](setup.md)
5. [testing.md](testing.md)
6. [roadmap.md](roadmap.md)
7. [deployment.md](deployment.md)

## Source

- [IskoCheck FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf) is the source of every US, FR, BR and NFR ID cited in these docs.
- EF Core reference: [EF Core MVC product catalog lab](guides/ef-core-mvc-sql-server-2025-guide.pdf) and [Entity Framework Core in ASP.NET Core MVC slides](guides/ef-core-mvc-slides.pdf). Database-specific guidance is superseded by PostgreSQL 17.
