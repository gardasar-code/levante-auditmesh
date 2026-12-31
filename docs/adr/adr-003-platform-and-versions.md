# ADR-003. Platform, toolchain and versions

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

> The .NET version is superseded by [ADR-012](adr-012-net-11.md).

## Context

The application has to be supported for years, build the same way everywhere and be updated deliberately. Versions were
checked on 31 December 2026 against nuget.org, the npm registry, the .NET release metadata and the Node.js release index.

## Alternatives

- **.NET 11.** Newer, but a standard-term release. An application gains little and has to migrate sooner.
- **Several target frameworks.** Useful for a library, only extra work for an application.
- **.NET 10 LTS only.** Chosen. Supported until 14 November 2028.

## Decision

| Area | Pinned | Rule |
|---|---|---|
| .NET SDK | 10.0.405 | `global.json`, roll forward to patches only; one `net10.0` target |
| ASP.NET Core, EF Core, `Microsoft.Extensions.*` | 10.x | Majors move only together with the target framework |
| Npgsql and its EF Core provider | 10.0.x | Same major as EF Core |
| Aspire | 17.0.2 | Development and tests only (ADR-010) |
| Quartz.NET | 4.11.0 | Hosting and System.Text.Json are inside the main package since 4.0 |
| MCP C# SDK | 2.5.0 | ADR-008 |
| OpenTelemetry | 1.22.0 | All packages together |
| Tests | xUnit v3 4.0.4 on Microsoft.Testing.Platform, NSubstitute 6.2.0 | No assertion library |
| PostgreSQL | 18 | The minor version and digest are pinned in Compose |
| Node.js | 26 LTS, npm with `package-lock.json` | Portal build and runtime |
| Next.js, React, MUI | 16.5.3, 19.3.1, 9.6.0 | Exact versions |
| TypeScript | 6.0.x | Not 7: `typescript-eslint` does not accept it yet |

Exact versions live in `Directory.Packages.props` and `package.json`. The table explains the choice and is not updated for
every patch.

The product version comes from the git tag. These contracts have their own integer version and change independently:
configuration, candidate, verification, report, REST (`/api/v1`), MCP tools, prompts, profiles. A breaking change adds a
new version; a reader rejects a version it does not know.

## Consequences

- A .NET 10 project can meet `NU1605` when a dependency asks for `Microsoft.Extensions.*` 11. It is solved by pinning a
  compatible version, never by suppressing the warning.
- Dependabot must ignore major updates of the packages tied to the target framework.

## Revisit when

The next LTS is released, or a required dependency drops .NET 10.

## Follow-up

#3 (toolchain files), #4 (update policy in Dependabot).
