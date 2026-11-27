# IskoCheck technical docs

Build docs for IskoCheck, an ASP.NET Core MVC app (.NET 10, SQL Server 2025; local-first) that implements [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf). This phase is docs only. Everything runs and is tested on local machines; hosting is out of scope (see [D2](decisions.md)).

## Documents

| Doc | What it covers |
|---|---|
| [decisions.md](decisions.md) | Decision log D1–D12 and the FSD discrepancies the docs resolve. |
| [architecture.md](architecture.md) | Stack, solution layout, request flow, services, real-time, security, configuration keys. |
| [data-model.md](data-model.md) | Entities, enums, indexes, data rules and development seed data. |
| [features.md](features.md) | F-001…F-007 and the built-in rules: behaviour, routes, UI strings, edge cases; FR traceability. |
| [setup.md](setup.md) | Local setup: prerequisites, one-time scaffold, after-clone steps, common tasks, phone testing, troubleshooting. |
| [testing.md](testing.md) | Test strategy, named tests mapped to FRs, manual review checklists. |
| [roadmap.md](roadmap.md) | Build milestones M0–M7 with scope, FRs closed and exit checks. |
| [ai-policy.md](ai-policy.md) | How the team may use AI while building: allowed explanations and reviews, what must not be pasted, and how to disclose it. |

## Contributing

Branch model, pull request rules and the daily git flow are in [CONTRIBUTING.md](../CONTRIBUTING.md).

## Reading order

1. [decisions.md](decisions.md)
2. [architecture.md](architecture.md)
3. [data-model.md](data-model.md)
4. [features.md](features.md)
5. [setup.md](setup.md)
6. [testing.md](testing.md)
7. [roadmap.md](roadmap.md)

## Source

- [IskoCheck FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf) is the source of every US, FR, BR and NFR ID cited in these docs.
- EF Core and database reference: [EF Core in ASP.NET Core MVC: Product Catalog lab with SQL Server 2025](guides/ef-core-mvc-sql-server-2025-guide.pdf) and [Entity Framework Core in ASP.NET Core MVC slides](guides/ef-core-mvc-slides.pdf).
