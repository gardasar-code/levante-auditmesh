# ADR-013. A project for untrusted input and processes

Status: accepted, [#9](https://github.com/gardasar-code/levante-auditmesh/issues/9). 31 December 2026. Extends
[ADR-002](adr-002-modular-monolith.md).

## Context

ADR-002 allows a new project when it has code and a boundary to protect. YAML, git, files of evidence and agents need libraries
and processes that the application layer must not know.

## Alternatives

- **Put it into the Host.** The Host would mix composition with parsing of hostile input.
- **A project per technology.** Four small projects with the same rules.
- **One project `AuditMesh.Infrastructure`.** Chosen.

## Decision

`AuditMesh.Infrastructure` references the application layer only and implements its ports for everything that reads untrusted
input or starts a process. It does not know the database, and `AuditMesh.Persistence.Postgres` does not know it.

## Consequences

One place to review for limits on size, time and paths.

## Revisit when

The executor of #22 needs a part of it without the rest.
