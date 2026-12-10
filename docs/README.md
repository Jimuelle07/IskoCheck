# IskoCheck technical docs

Build docs for IskoCheck, an ASP.NET Core MVC app (.NET 10, PostgreSQL 17) that implements [FSD v0.2 (approved)](idea/IskoCheck_FSD_v0.2.pdf). Development and tests run locally; production uses Render, Vercel and Neon under [D13](decisions.md#d13-database-on-postgresql-neon) and [D15](decisions.md#d15-free-tier-hosting-on-render-behind-a-vercel-rewrite).

## Documents

| Doc | What it covers |
|---|---|
| [decisions.md](decisions.md) | Decision log D1–D15 and the FSD discrepancies the docs resolve. |
| [architecture.md](architecture.md) | Stack, solution layout, request flow, services, real-time, security, configuration keys. |
| [data-model.md](data-model.md) | Entities, enums, indexes, data rules and development seed data. |
| [features.md](features.md) | F-001…F-007 and the built-in rules: behaviour, routes, UI strings, edge cases; FR traceability. |
| [setup.md](setup.md) | Local setup: prerequisites, one-time scaffold, after-clone steps, common tasks, phone testing, troubleshooting. |
| [testing.md](testing.md) | Test strategy, named tests mapped to FRs, manual review checklists. |
| [roadmap.md](roadmap.md) | Build milestones M0–M7 with scope, FRs closed and exit checks. |
| [deployment.md](deployment.md) | In effect (D13, D15): free-tier deployment on Render, Vercel and Neon, worst-case sizing, quotas, runbook, load test and one-time production setup. |
| [ai-policy.md](ai-policy.md) | How the team may use AI: allowed explanations and reviews, disclosure, the [precedence rule](ai-policy.md#precedence-the-docs-always-win) (P1), [docs authority](ai-policy.md#precedence-the-docs-always-win) (P2: AI may draft docs; drafts count only after a PR into `dev` or `main` whose final head commit was either pushed by `@Jimuelle07` himself, shown as his push in the PR timeline, or approved by `@Jimuelle07` in a GitHub review of that exact commit is merged; commit author or committer names and emails never count, because anyone can set them), and [M6/M7 read-only tutor mode](ai-policy.md#m6-and-m7-read-only-tutor-mode) (R1–R6). |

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
- EF Core reference: [EF Core MVC product catalog lab](guides/ef-core-mvc-sql-server-2025-guide.pdf) and [Entity Framework Core in ASP.NET Core MVC slides](guides/ef-core-mvc-slides.pdf). Database-specific guidance is superseded by D13.
