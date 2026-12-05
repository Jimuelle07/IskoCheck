<!--
Thanks for the pull request. Keep it small, one issue per PR.
Target branch: `dev`. Pull requests to `main` must come from `dev` only
(the main-source-guard check enforces this).
-->

## Closes

Closes #<issue number>

## What changed

<!-- Two or three sentences in plain English. What does this PR do, and which milestone (M0-M7) does it belong to? -->

## How to test

<!-- Numbered steps a reviewer can follow on their own machine. Example:
1. Run `dotnet run --project src/IskoCheck.Web`
2. Sign in as a rep assigned to the Canteen window
3. Open /Status, post "Long queue", save
4. Open / and check the Canteen card says "Long queue"
-->

1.
2.
3.

## Checklist

- [ ] The required `ci / build-test` check is green (merging into `dev` and `main` is blocked while it is red)
- [ ] `dotnet test` passes locally
- [ ] Screenshots attached for any UI change, taken at a 360 px wide phone viewport
- [ ] No secrets committed (passwords, connection strings, keys live in user-secrets or environment variables only)
- [ ] No payment fields and no staff or student names on public pages (FR-013, FR-014)
- [ ] Docs updated if names, routes or rules changed (`docs/features.md`, `docs/data-model.md`, `docs/architecture.md`, `docs/testing.md`)

## AI use

<!-- Describe how AI helped: concepts explained, errors debugged, wording checked, or code reviewed.
For M6/M7, AI may explain, review and ask questions; requested drafts of protected docs are the only file-edit exception (P2). Disclose any AI-drafted docs text here.
Write "None" if you did not use AI. Do not paste AI-written feature code, tests, views or migrations. -->
