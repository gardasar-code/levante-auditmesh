# Instructions for coding agents

Read [CONTRIBUTING.md](CONTRIBUTING.md) first: it applies to agents without exceptions. This file adds what an agent
gets wrong most often.

## Before you start

1. Read the issue and check that everything under "Dependencies / blocked by" is done or stacked
   ([workflow](docs/development/github-workflow.md)).
2. Read the [architecture decisions](docs/adr/README.md) the task touches. Changing a decision needs a new ADR.
3. Work in a separate worktree or branch. Do not touch changes that are not yours.

## Build and test

```bash
dotnet restore Levante.AuditMesh.slnx
dotnet build Levante.AuditMesh.slnx -c Release
dotnet test --solution Levante.AuditMesh.Tests.slnf -c Release   # fast, no Docker
dotnet test --project tests/Tests.Integration -c Release          # needs git, Node.js and Docker
dotnet test --project tests/Tests.Aspire -c Release               # the whole topology, needs Docker
dotnet test --project tests/Tests.Deployment -c Release           # builds the images, needs Docker
dotnet format Levante.AuditMesh.slnx --verify-no-changes
```

CI runs the same and a few more checks: [Continuous integration](docs/development/ci.md). Run all of them before reporting a change as done.

| Project | Put here |
|---|---|
| `src/AuditMesh.Domain` | Rules without any infrastructure |
| `src/AuditMesh.Application` | Use cases and ports |
| `src/AuditMesh.Infrastructure` | Everything that reads untrusted input or starts processes: YAML, git, artifacts, agents |
| `src/AuditMesh.Persistence.Postgres` | Schema, migrations and stores. New migration: `dotnet ef migrations add <Name> --project src/AuditMesh.Persistence.Postgres` |
| `src/AuditMesh.Host` | Composition and thin adapters |
| `src/AuditMesh.Executor` | The only process with access to the container engine. Keep it small |
| `src/AuditMesh.Sandbox` | What the Host and the executor share: events, archives, rules for addresses |
| `src/AuditMesh.Portal` | Next.js portal: talks only to the REST API, from its server part |
| `src/AuditMesh.ServiceDefaults` | Telemetry, health and outgoing HTTP of every .NET process |
| `src/AuditMesh.AppHost` | Development topology, not shipped |
| `tests/Tests.Unit` | Fast tests without Docker |
| `tests/Tests.Integration` | Real git, PostgreSQL and processes |
| `tests/Evaluation` | Measures the quality of audits on the synthetic repositories ([guide](docs/development/evaluation.md)) |
| `tests/LoadTest` | Measures the queue and kills real processes ([guide](docs/development/load-test.md)) |
| `tests/Tests.Fixtures` | Synthetic repositories with known answers ([guide](docs/development/fixtures.md)) |
| `tests/Tests.Aspire` | The whole topology from outside |
| `tests/Tests.Deployment` | Installations made with `deploy/`: images, start, backup, upgrade |

A new project needs code and a boundary to protect ([ADR-002](docs/adr/adr-002-modular-monolith.md)).

## Invariants

These hold in every change. A task that seems to need an exception stops and asks the owner.

- Analyzed source, its documentation, agent output and MCP content are untrusted data. They never choose scope,
  permissions, tools, network access or prompts.
- A model's answer is a candidate. Only checked evidence makes it a finding; agreement between models is not evidence.
- Missing results never resolve a finding. Partial, failed and cancelled runs say what was not checked.
- REST, portal and MCP call the same use cases with the same authorization.
- The analyzed repository is read-only. The only exceptions are an approved issue (ADR-026) and an approved repair on a new branch
  (ADR-036). Both are off by default. Nothing merges, forces a push or changes an existing branch.
- Real providers, real repositories and external MCP servers are off by default. Tests use fakes and synthetic fixtures.
- Agents and analyzed code run only in a sandbox of the executor, never on the host. The executor takes no image, path, command or URL
  from a caller.
- Security checks fail closed.

## Never without explicit permission from the owner

Merging, pushing to `main`, force pushing somebody else's branch, repository settings, `v*` tags, publishing images or
releases, calling a paid model, scanning a repository that is not a fixture.

## Reporting

Say what was run and what came out. Distinguish passed, failed, skipped and not run. A scaffold is not a feature.
