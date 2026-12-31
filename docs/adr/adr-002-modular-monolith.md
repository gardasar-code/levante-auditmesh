# ADR-002. Modular monolith with a separate execution boundary

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

The product needs an API, a scheduler, a queue worker, an MCP endpoint and, later, a place where agents and tests run on
untrusted code. The first four share data and rules. The last one must not share anything with them.

## Alternatives

- **Services per capability.** Independent scaling, at the price of distributed transactions between runs, tasks and
  findings before there is any load to justify it.
- **One process for everything, agents included.** Simplest, but a compromised agent would sit next to the database
  password.
- **One control-plane process, a separate executor.** Chosen.

## Decision

1. `AuditMesh.Host` is one ASP.NET Core process: REST, MCP server, Quartz scheduler and queue workers.
2. The process that starts agent and test containers is separate, has a narrow authenticated job protocol, and is the only
   one with access to a container runtime. Until it exists, only in-process fakes run: there is no "temporary" direct mode.
3. Code is split by responsibility:

   | Project | Contains | May reference |
   |---|---|---|
   | `AuditMesh.Domain` | Runs, findings, evidence, graph, access rules | Only the base class library |
   | `AuditMesh.Application` | Use cases, ports, authorization, planning, reconciliation | Domain |
   | `AuditMesh.Persistence.Postgres` | EF Core model, migrations, queue SQL | Application |
   | `AuditMesh.Host` | Composition, REST and MCP adapters, workers | All of the above |
   | `AuditMesh.ServiceDefaults` | Telemetry, health, discovery | Nothing of ours |
   | `AuditMesh.AppHost` | Development topology | Nothing of ours, projects are added by path |

4. A project is added when it has code and a boundary to protect, not in advance. Tests check the direction of references.

## Consequences

- One transaction covers a state change and its outbox record.
- Workers scale by starting more Host instances against the same queue, so the claim protocol of ADR-004 has to be correct
  from the start.
- Presentation adapters contain no rules, or REST and MCP will diverge.

## Revisit when

Measured load needs separate scaling, or one module needs a different release cadence.

## Follow-up

#3 (scaffold), #6 (access contracts), #22 (executor), #47 (scale-out).
