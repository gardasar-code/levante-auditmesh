[Русский](CONTRIBUTING.ru.md) | **English**

# Contributing

You need the .NET SDK from [`global.json`](global.json), Node.js 26 and, for the whole topology, Docker.

```bash
dotnet restore Levante.AuditMesh.slnx
dotnet build Levante.AuditMesh.slnx -c Release
dotnet test --solution Levante.AuditMesh.Tests.slnf -c Release   # fast, no Docker
dotnet test --project tests/Tests.Aspire -c Release               # the whole topology and the portal in a browser, needs Docker
dotnet format Levante.AuditMesh.slnx --verify-no-changes
```

The portal has its own checks in `src/AuditMesh.Portal`: `npm ci`, `npm run typecheck`, `npm run lint`, `npm test`. After a change of the API
run `npm run api` and commit the generated client. The browser tests need `npx playwright install chromium` once.

Run everything locally with PostgreSQL, Host, portal and synthetic repositories. The console prints the address of the Aspire dashboard with the logs,
traces and addresses of the services:

```bash
dotnet run --project src/AuditMesh.AppHost
```

The reasons behind the rules are in [ADR-001](docs/adr/adr-001-engineering-conventions.md).

## Rules

- Identifiers, code comments, XML docs, log and exception messages, CI, commits, issues and pull requests are in English.
- User documentation is in English with a Russian copy next to it in a `*.ru.md` file; a change goes into both files.
  Architecture decisions, documents in `docs/development` and `AGENTS.md` are in English only.
- Never publish private data: names, paths, addresses, source or findings of private repositories, credentials, raw model
  transcripts. Examples and fixtures are synthetic and written for this project.
- Do not copy code, prompts or test sets from other projects without a license check recorded in the pull request.
- Warnings are errors. Run `dotnet format Levante.AuditMesh.slnx` before committing.
- Dependency versions are set only in `Directory.Packages.props`. After a change run `dotnet restore` and commit the changed
  `packages.lock.json` files: CI restores in locked mode.
- Tests: xUnit v3 with its own assertions, NSubstitute, names `Should_X_When_Y`.
- Every new behavior has a test, including the way it fails. A skipped test is reported as skipped, not as passed.

## Branches and pull requests

- A task is a GitHub issue from the [roadmap](docs/roadmap/README.md). Branch from `main`:
  `feature/<issue number>-<short>`, for example `feature/3-solution-scaffold`.
- One bounded task per pull request. `Closes #N` only when every acceptance criterion is met, otherwise `Refs #N`.
- Every commit is a complete step that builds, with a subject `type: what was done` (`feat`, `fix`, `test`, `docs`,
  `build`, `ci`) and no body.
- A task that depends on an unmerged pull request is stacked: its pull request targets the branch of the previous one. See
  [stacked pull requests](docs/development/github-workflow.md#stacked-pull-requests).
- Only the owner merges, changes repository settings and creates `v*` tags.

## Changelog

[`CHANGELOG.md`](CHANGELOG.md) and [`CHANGELOG.ru.md`](CHANGELOG.ru.md) follow [Keep a
Changelog](https://keepachangelog.com/en/1.1.0/). The author of a pull request adds an entry to "Unreleased" in both files
when a user or an operator will notice the change: `**Area:** what changed (#issue number)`.
