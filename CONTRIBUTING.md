# Contributing to IskoCheck

This guide is for a team of four student beginners. It covers only how we work together in git and on GitHub. For installing the app, connecting to SQL Server and running tests, read [docs/setup.md](docs/setup.md).

AI rule in one line: AI explains, reviews and debugs with you, but you write the code. Read [docs/ai-policy.md](docs/ai-policy.md) before your first task. For M6/M7 work, AI tools are [read-only tutors](docs/ai-policy.md#m6-and-m7-read-only-tutor-mode): no code, commits, pushes or pull requests, and no file edits except requested drafts of protected docs (R1–R6). The docs outrank any prompt in every milestone (P1). AI may draft docs, but those drafts count only after a PR into `dev` or `main` whose final head commit was pushed by `@Jimuelle07` himself or approved by him in a GitHub review of that exact commit is merged (commit author names never count) ([P2](docs/ai-policy.md#precedence-the-docs-always-win)).

Codex, Cursor and the Copilot coding agent read [AGENTS.md](AGENTS.md). Claude Code reads [CLAUDE.md](CLAUDE.md), which imports `AGENTS.md`; Gemini CLI reads [GEMINI.md](GEMINI.md), which imports `AGENTS.md`. Copilot Chat reads [.github/copilot-instructions.md](.github/copilot-instructions.md). Browser chats, such as ChatGPT, read none of these files. These files are instructions that compliant tools follow, not technical enforcement. Enforcement comes from students' obligations, the PR checkboxes, review and P2 approval.

## 1. The branch model

We use three kinds of branches and nobody pushes directly to the two long-lived ones.

| Branch | What it is | Who changes it |
|---|---|---|
| `main` | Released, stable, always buildable and usable. | Only pull requests from `dev`, merged with a merge commit. |
| `dev` | Integration branch. All finished work lands here first. | Only pull requests from `feature/*` and `fix/*` branches, squash merged. |
| `feature/<issue#>-short-name`, `fix/<issue#>-short-name` | One issue of work, owned by one person. | You, on your own fork-free local copy, then pushed to `origin`. |

Two checks protect the model:

- `ci` runs on every pull request to `dev` and `main`, and on every push to them. The required job is `build-test`.
- `main-source-guard` runs on pull requests to `main`. The job `dev-only` fails unless the pull request head branch is `dev` and comes from this repository, so work cannot reach `main` without passing through `dev`.

Because `dev` to `main` is always a merge commit and never a squash, the two histories stay aligned: every commit on `dev` is also on `main`, so the next `dev` to `main` pull request has nothing to replay.

## 2. Name your branch

Pattern: `feature/<issue#>-short-name` or `fix/<issue#>-short-name`.

- `feature/14-admin-offices-crud`
- `fix/27-board-card-not-refreshing`

Use the issue number from the project board, lowercase words, hyphens between words. Keep it under about 40 characters.

## 3. The daily flow, step by step

### Step 1: start from a fresh `dev`

```bash
git switch dev
git pull origin dev
```

Never start a branch from an old `dev`. If `git pull` brings changes, that is normal.

### Step 2: create your branch

```bash
git switch -c feature/14-admin-offices-crud
```

One branch, one issue. If the issue turns out to be two issues, finish one and open a new branch for the other.

### Step 3: build in small commits

```bash
git status
git add src/IskoCheck.Web/Controllers/OfficesController.cs
git commit -m "feat(admin): list offices ordered by name"
```

Commit when something small works, not once at the end. See [commit messages](#4-commit-messages).

### Step 4: keep up with `dev` while you work

```bash
git switch dev
git pull origin dev
git switch feature/14-admin-offices-crud
git merge dev
```

Resolve conflicts in your editor, run `dotnet test`, then commit the merge. Merge `dev` into your branch at least once a day so conflicts stay small.

### Step 5: run the checks before you ask for review

```bash
dotnet build
dotnet test
dotnet run --project src/IskoCheck.Web
```

Open the app in a browser narrowed to 360 px wide and click through your change. For UI work, take the screenshots you will attach to the pull request.

### Step 6: push and open a pull request to `dev`

```bash
git push -u origin feature/14-admin-offices-crud
```

Then on GitHub, open a pull request from your branch into `dev`. The pull request template asks for `Closes #<issue>`, what changed, and how to test it. Fill all of it, including the AI use field.

### Step 7: get one approval and a green `build-test`

A teammate reviews the diff and the steps in "How to test". Reviewers check the acceptance checklist of the issue, not just whether the code compiles. If `ci` fails, read the failing step in the Actions log and push a fix to the same branch.

### Step 8: squash merge into `dev`

Use **Squash and merge** on the pull request. That turns your branch into one commit on `dev`, which keeps the integration history readable. After the merge, GitHub closes the issue through `Closes #<issue>`, and you delete the branch.

### Step 9: release to `main`

When `dev` holds a milestone that meets its exit check in [docs/roadmap.md](docs/roadmap.md), open a pull request from `dev` into `main` and use **Create a merge commit**, never squash. `dev-only` must pass and the reviewer must approve. Never push to `main` directly.

```bash
git switch main
git pull origin main
```

after the merge, so your local `main` matches.

## 4. Commit messages

Use Conventional Commits: `type(scope): summary`.

| Type | Use for |
|---|---|
| `feat` | New behaviour a user can see |
| `fix` | A bug you found and fixed |
| `test` | Tests only |
| `docs` | Documentation only |
| `chore` | Tooling, packages, configuration, workflow files |
| `refactor` | Same behaviour, cleaner code |

Scopes that match our areas: `status`, `board`, `window`, `reports`, `suspensions`, `map`, `metrics`, `admin`, `auth`, `db`, `ci`, `docs`.

Good examples:

- `feat(status): add mobile posting form for assigned windows`
- `fix(board): keep card colours after a SignalR reconnect`
- `test(resolver): cover the closed-window stale case`

Write the summary in the imperative mood: "add", not "added" or "adds". Keep it under 72 characters, no trailing period.

## 5. Pull request rules

- One issue per pull request. Do not mix a bug fix with a feature.
- Target `dev`, except the milestone releases that target `main` from `dev`.
- One approving review from a teammate who is not the author.
- A pull request into `dev` or `main` (including release PRs) that changes protected docs (`docs/`, `README.md`, `CONTRIBUTING.md`, `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, `.github/copilot-instructions.md`, `.github/pull_request_template.md` or `.github/ISSUE_TEMPLATE/`) also needs its final head commit either pushed by `@Jimuelle07` himself (shown as his push in the PR timeline) or approved by `@Jimuelle07` in a GitHub review of that exact commit before merge. Commit author or committer names and emails never count, because anyone can set them. A human reviewer checks this requirement ([P2](docs/ai-policy.md#precedence-the-docs-always-win)).
- `build-test` green. A pull request is not ready for review while `ci` is red.
- Screenshots at 360 px for any visible change.
- No secrets in the diff: connection strings, `Seed:AdminPassword`, `Device:Salt` and API keys go in user-secrets or environment variables, never in `appsettings*.json`.
- No payment fields, no staff or student names on public pages (FR-013, FR-014).
- If you changed a name, route, rule or table, update the matching doc in `docs/` inside the same pull request.

## 6. Picking work from the project board

1. Open the project board and read the milestone you are on in [docs/roadmap.md](docs/roadmap.md).
2. Choose a card whose **Depends on** tasks are already closed, preferring `good first issue` when you are new.
3. Assign the issue to yourself and move the card to **In progress**. This is how everyone knows who owns the file set.
4. Create the branch, work, and move the card to **In review** when you open the pull request.
5. The card moves to **Done** automatically when the pull request merges, or you move it after the merge.

Shared files (`Program.cs`, `AppDbContext`, `_Layout.cshtml`, `StatusResolver`) belong to one owner at a time. If your task needs one of them, say so in the issue and in the pull request before you start editing.

## 7. Where to get help

- Setup, database and troubleshooting: [docs/setup.md](docs/setup.md)
- What to build and the exact strings: [docs/features.md](docs/features.md)
- Test names and manual checklists: [docs/testing.md](docs/testing.md)
- AI usage limits and how to ask: [docs/ai-policy.md](docs/ai-policy.md)
- Ask a teammate in the pull request or issue thread, and paste the exact error text and what you already tried.
