[Русский](README.ru.md) | **English**

# Levante.AuditMesh

A self-hosted platform for continuous AI auditing of source code. It is meant to look for real defects on a schedule, check
every candidate against the exact source revision, and keep the history of findings, including defects that appear on the
border between two repositories.

> **Status: early development.** Nothing has been released. This page describes the goal and says what exists today. No
> independent security audit has been performed.

## What exists today

| Area | State |
|---|---|
| Engineering conventions, contribution and security policy | In the repository |
| The whole path of an audit: schedule or manual start, fixed commits, plan, analysis, independent check, findings with history, report | Works and is tested on synthetic repositories, **with a fake agent** |
| Links and contracts between .NET and TypeScript repositories, context from external MCP servers | Work |
| REST API, portal and MCP server with the same rights | Work |
| Real models | **Off by default.** A model server was tried with one local model on synthetic repositories and on this one: it finds real defects, but [misses the targets](docs/development/evaluation.md#results). Codex and Claude Code were tested against an invented provider only. The fake agent knows a few patterns and does not audit anything |
| Isolated execution in disposable containers | Works and is tested with hostile programs |
| [Installation](docs/operations/deployment.md) with Docker Compose, backup, upgrade | Works. Images are not published, you build them |
| Messages about results, issues in GitHub and GitLab, repairs as draft requests | Work against stand-ins, never tried with the real services. Off by default |

This is the first complete slice, not the minimal product. It shows that the parts fit together. What is proven and what is not is in the [roadmap](docs/roadmap/README.md).

## Try it

You need Docker, Node.js 26 and the .NET SDK from [`global.json`](global.json). No model and no account is used, nothing is paid for.

```bash
git clone https://github.com/gardasar-code/levante-auditmesh.git
cd levante-auditmesh
dotnet run --project src/AuditMesh.AppHost
```

1. Open the dashboard at the address from the console and wait until every resource is running.
2. Copy the value of the parameter `access-token`, open the resource `portal` and sign in.
3. Choose the workspace `demo` and start an audit. After some seconds it has four findings. "A field that can be null is used without a check"
   has evidence in two repositories.

The repositories, the settings and the database are created at the start and removed at the end. The API is at `http://localhost:5380`, the MCP
server at `http://localhost:5380/mcp` with the same token.

## What it is going to be

- **Audits, not chat.** A run fixes a set of commits, plans bounded units of work, looks for candidates, verifies them
  independently and reconciles them with earlier findings.
- **Evidence first.** A finding points at a repository, a full commit SHA, a file and a line range, and carries the
  arguments against it. "Nothing found" is never presented as "the code is correct": what was not checked is listed.
- **Cross-repository contracts.** A typed dependency graph connects providers and consumers, and a contract defect needs
  evidence from both sides.
- **One model, three doors.** REST API, web portal and MCP server use the same use cases and the same authorization.
- **People decide.** AuditMesh merges nothing. An issue, or a branch with a proposed repair, is written only if the settings
  allow it and an administrator has approved its exact content.

## Documentation

- [Roadmap](docs/roadmap/README.md)
- [Architecture overview](docs/architecture/overview.md), [product mind map](docs/architecture/mind-map.md) and [decisions](docs/adr/README.md)
- [Installation](docs/operations/deployment.md), [settings](docs/operations/settings.md), [findings](docs/operations/findings.md), [links between repositories](docs/operations/graph.md), [API and reports](docs/operations/api.md), [MCP server](docs/operations/mcp.md), [external context](docs/operations/context.md), [portal](docs/operations/portal.md), [executor](docs/operations/executor.md), [agents](docs/operations/agents.md), [regression tests](docs/operations/tests.md), [facts of compilers](docs/operations/analysis.md), [results of static analysis](docs/operations/alerts.md), [webhooks and messages](docs/operations/webhooks.md), [SARIF and issues](docs/operations/publishing.md), [repairs](docs/operations/repairs.md), [limits of the integrations](docs/operations/integrations.md), [access](docs/operations/access.md), [monitoring](docs/operations/monitoring.md), [several processes](docs/operations/scaling.md), [releases](docs/operations/releases.md), [pilot](docs/operations/pilot.md), [database](docs/operations/database.md) and [threat model](docs/security/threat-model.md)
- [Contributing](CONTRIBUTING.md), [Security](SECURITY.md), [Changelog](CHANGELOG.md)

## License

[Apache-2.0](LICENSE)
