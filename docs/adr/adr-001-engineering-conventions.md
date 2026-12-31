# ADR-001. Repository engineering and release conventions

Status: accepted, [#1](https://github.com/gardasar-code/levante-auditmesh/issues/1). 31 December 2026.

> The .NET version is superseded by [ADR-012](adr-012-net-11.md).

## Context

AuditMesh starts from an empty repository. [Levante.Keyshift](https://github.com/gardasar-code/levante-keyshift), a library
by the same owner, already has working conventions for builds, reviews, CI and releases. They were read at commit
[`d8e69ec`](https://github.com/gardasar-code/levante-keyshift/tree/d8e69ec6c4b3dd342db3aeaa7167bd667c58a41d)
(`d8e69ec6c4b3dd342db3aeaa7167bd667c58a41d`), and its active rulesets were read through the GitHub API on the same day.

Keyshift is a cryptographic SDK published to nuget.org. AuditMesh is an application delivered as containers. So the way of
working transfers, and much of the packaging does not.

## Alternatives

- **Fork Keyshift and remove the domain.** Fast, but leaves a history, names and settings that do not belong here.
- **Start from a generic template.** Loses practices that are already proven for this owner.
- **Review practice by practice.** Chosen.

## Decision

### Adopted as is

| Practice | Note |
|---|---|
| Issue → `feature/<n>-<short>` → pull request → checks → linear history | Rebase merge only, once the owner applies the setting |
| Commit subject `type: what was done`, no body, every commit complete | `feat`, `fix`, `test`, `docs`, `build`, `ci` |
| `.slnx` solution and a fast `.slnf` filter without Docker | #3 |
| Central package management, transitive pinning, lock files, locked restore in CI | #3 |
| Warnings as errors, nullable, recommended analyzers, code style in build, NuGet audit of transitive packages | #3 |
| nuget.org as the only source, with source mapping | #3 |
| Version from the git tag through MinVer | #3 |
| Microsoft.Testing.Platform, xUnit v3, `Should_X_When_Y` | #3 |
| Empty default workflow permissions, actions pinned by full SHA, checkout without persisted credentials | #4 |
| Changed-scope script taken from the protected base, unknown files run every check | #4 |
| Secret scan of the whole history, CodeQL, Scorecard, grouped Dependabot | #4 |
| Private vulnerability reports, honest statement that there was no audit | This change |
| Keep a Changelog in English and Russian | This change |

### Adapted

| Practice | Keyshift | AuditMesh | Why |
|---|---|---|---|
| Target framework | `net10.0` and `net11.0` | `net10.0` only | An application has one runtime; .NET 10 is LTS until November 2028 |
| SDK | 11.0.101 | 10.0 line | Same reason |
| Tests on Windows and macOS | Required | Linux only at first | The product ships as Linux containers |
| `ConfigureAwait(false)` | Required in `src/` | Not required (CA2007 off) | ASP.NET Core and workers have no synchronization context |
| XML documentation file | Everywhere | Contracts only where it helps | No published API surface |
| Release artifact | NuGet packages | Container images and a Compose bundle | [#36](https://github.com/gardasar-code/levante-auditmesh/issues/36) |
| Russian copies | All documents | User documentation; ADRs and `docs/development` are in English only | Two copies of engineering notes drift apart |
| Architecture decisions | `docs/architecture/decisions` | `docs/adr` | Shorter, everything else in the format is kept |
| Integration tests | Vault and OpenBao through Aspire | PostgreSQL and the whole topology through Aspire | Different dependencies |

### Rejected

| Practice | Why |
|---|---|
| Public API baseline, package validation, NuGet publishing | No package is published. REST, MCP, configuration and schemas get their own versions |
| Website, landing page, DocFX | Not needed for the MVP; the product portal is a different thing |
| Cryptographic core, Vault adapters, wire format, test vectors | Another domain. AuditMesh does not depend on Keyshift |
| Native AOT, TLS group and allocation checks | No matching requirement |
| Mutation testing, fuzzing as required checks | Revisit for parsers when they exist |

### Licensing

Both projects are Apache-2.0 with the same copyright holder. The security policy and configuration files are adapted from
Keyshift. No domain code, prompt or test data is copied.

### Order of dependent work

Only the owner merges. To keep dependent tasks moving, a task may start when the pull request of its prerequisite meets all
acceptance criteria and its available checks are green. It is then stacked on that branch and cannot be merged or closed
before it. This is the recorded exception that the [roadmap
tracker](https://github.com/gardasar-code/levante-auditmesh/issues/52) allows.

## Consequences

- Tools and rules are familiar to anyone who worked on Keyshift.
- Settings do not transfer with files. What is applied and what is only proposed is recorded in [GitHub
  workflow](../development/github-workflow.md).
- Stacked branches have to be rebased when a lower pull request changes.

## Revisit when

A NuGet package or SDK is published, a second maintainer joins, or .NET 10 leaves support.
