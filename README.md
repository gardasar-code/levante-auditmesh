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
| Host with version over REST and MCP, portal shell, PostgreSQL, started together by Aspire | Runs and is tested, does nothing useful yet |
| Access tokens, roles and workspace scopes for the API and MCP | Work; there is no data to protect yet |
| Everything else in the [roadmap](docs/roadmap/README.md) | Not implemented yet |

## What it is going to be

- **Audits, not chat.** A run fixes a set of commits, plans bounded units of work, looks for candidates, verifies them
  independently and reconciles them with earlier findings.
- **Evidence first.** A finding points at a repository, a full commit SHA, a file and a line range, and carries the
  arguments against it. "Nothing found" is never presented as "the code is correct": what was not checked is listed.
- **Cross-repository contracts.** A typed dependency graph connects providers and consumers, and a contract defect needs
  evidence from both sides.
- **One model, three doors.** REST API, web portal and MCP server use the same use cases and the same authorization.
- **Report only.** AuditMesh does not change the code it analyzes, does not open issues and does not merge anything.

## Documentation

- [Roadmap](docs/roadmap/README.md)
- [Architecture overview](docs/architecture/overview.md) and [decisions](docs/adr/README.md)
- [Settings](docs/operations/settings.md), [findings](docs/operations/findings.md), [links between repositories](docs/operations/graph.md), [API and reports](docs/operations/api.md), [MCP server](docs/operations/mcp.md), [external context](docs/operations/context.md), [portal](docs/operations/portal.md), [access](docs/operations/access.md), [database](docs/operations/database.md) and [threat model](docs/security/threat-model.md)
- [Contributing](CONTRIBUTING.md), [Security](SECURITY.md), [Changelog](CHANGELOG.md)

## License

[Apache-2.0](LICENSE)
