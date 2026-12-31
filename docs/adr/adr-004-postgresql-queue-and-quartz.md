# ADR-004. PostgreSQL as the only store, its own queue, Quartz for time only

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

Runs last long, workers die, and the same trigger can arrive twice. State, queue and schedule have to survive a restart
together. An audit must not be lost and must not produce duplicate findings.

## Alternatives

- **A message broker.** Adds a second source of truth and an extra component to operate.
- **Long Quartz jobs.** Quartz knows when to start, but has no leases with fencing, checkpoints or partial results.
- **A workflow engine.** Powerful, heavy, and hides the states the product has to show.
- **PostgreSQL queue, Quartz for triggers.** Chosen.

## Decision

1. **One PostgreSQL database.** Application tables live in schema `auditmesh`, Quartz tables in `quartz`. We never write to
   Quartz tables ourselves.
2. **EF Core** for the model, migrations and ordinary transactions. **Plain SQL** for claiming, renewing and completing
   tasks, where the exact locking matters.
3. **A Quartz job only creates a run request and returns.** The key of a scheduled run is workspace, schedule and planned
   UTC instant, unique in the database. A manual run uses the caller's idempotency key.
4. **A missed schedule** gives at most one catch-up run.
5. **A task is claimed** with `FOR UPDATE SKIP LOCKED` and gets a lease with an expiry and a fencing number that grows with
   every claim. Renewal, checkpoint and completion compare the number, so a late worker cannot write.
6. Delivery is at least once. Every stage is idempotent, and reconciliation of findings is one transaction.
7. **Migrations are a separate one-shot step.** The Host does not migrate itself; it is not ready while the schema is older
   or newer than it expects.

## Consequences

- One backup covers everything except artifacts (ADR-011).
- Throughput is limited by PostgreSQL. Audit tasks take minutes, so the queue is not the bottleneck.
- Tests of the queue need a real PostgreSQL, never an in-memory provider.

## Revisit when

Claiming becomes visible in latency, or a second scheduler instance is needed (Quartz clustering).

## Follow-up

#8 (schema), #11 (queue and scheduler), #47 (scale-out).
