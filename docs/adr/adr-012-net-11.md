# ADR-012. .NET 11 as the target platform

Status: accepted by the owner. 31 December 2026. Supersedes the .NET, EF Core and Npgsql rows of
[ADR-003](adr-003-platform-and-versions.md) and the target framework and SDK rows of
[ADR-001](adr-001-engineering-conventions.md). The rest of both stays in force.

## Context

ADR-003 chose .NET 10 because it is a long-term release and .NET 11 "has to migrate sooner". The release metadata does not
support that: **both are supported until 14 November 2028**. Nothing has been released yet, so a change costs little now.

## Alternatives

- **Stay on .NET 10.** Same end of support, older runtime and language.
- **Both targets.** Only extra work for an application.
- **.NET 11 only.** Chosen.

## Decision

| Area | Pinned | Rule |
|---|---|---|
| .NET SDK | 11.0.101 | `global.json`, roll forward to patches only; one `net11.0` target, C# 15 |
| ASP.NET Core, EF Core, `Microsoft.Extensions.*` | 11.x | Majors move only together with the target framework |
| Npgsql and its EF Core provider | 11.0.x | Same major as EF Core |

The synthetic repositories target `net11.0` too: their tests run the built code and need its runtime.

## Consequences

- The `NU1605` conflicts expected in ADR-003 do not appear: the packages and the framework have one major version.
- A dependency without a `net11.0` build is used through its `net10.0` or `netstandard` build.

## Revisit when

.NET 12 is released: it is the next long-term release.

## Follow-up

#3 (toolchain), #7 (fixtures), #33 (container images).
