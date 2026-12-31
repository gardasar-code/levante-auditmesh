# ADR-026. A person approves the exact texts, an outbox writes them once

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-002](adr-002-modular-monolith.md) and
[ADR-008](adr-008-shared-access-and-contracts.md).

## Context

A finding has to reach the tracker of a team. An issue is the first thing AuditMesh writes outside. It retells private source code, other
people get a notification, and it cannot be taken back. A tracker can also write an issue and lose the answer on the way.

## Options

- **What is approved:** a rule such as "all severe findings of this repository", or the texts themselves. Chosen: the texts. A rule would also
  cover words that nobody has read, and they come from a model.
- **How to avoid duplicates:** an idempotency key of the tracker, or a mark in the issue. GitHub and GitLab have no such key for issues. Chosen:
  a mark, which is looked for before every creation.
- **Where the work waits:** the queue of audits, or a table of its own. Chosen: its own. A delivery belongs to no run and must not wait for one.
- **SARIF:** made on request, or written with the report. Chosen: written with the report. A file that was downloaded twice has to be the same.

## Decision

1. SARIF 2.1.0 is a third form of the report. Each repository is a `run` of its own, a finding appears once, and the other places are
   related locations. There are no lines of source, no names of people and no addresses of repositories. `partialFingerprints` holds the id
   of the finding. The mapping has a version.
2. A **plan** is a dry run: it stores the texts as they would be sent and calls nobody. It is valid for 24 hours.
3. An **approval** names the hash of the plan. It needs the right `Publish` (administrators), a target that is switched on in the settings and
   that still points to the same place. There is no tool of MCP for it.
4. The approval and the deliveries are saved in one transaction. A worker takes one delivery of a destination at a time, with a lease and a
   number that grows. A late worker cannot save its result.
5. Every attempt looks for the mark first. The time of a lease is three times the limit of an attempt, so a request that was given up has
   ended before somebody looks again.
6. Before sending, the version of the finding and the target are compared with the approval. If one differs, nothing is sent.
7. Words of agents and repositories are written so that they mention nobody, refer to no other issue and run no command of the tracker.
8. The issue of a finding is remembered for its destination. The next plan updates or closes it, and only when the meaning has changed.

## Consequences

- Publishing is never automatic. For many findings that is work for a person.
- A person who removes the mark from an issue and an installation that lost its database can together make a second issue.
- Comments and labels of people stay, changes of title and body are overwritten.
- Plans are kept and retell source code. They need the same protection as reports.

## Revisit when

A tracker offers idempotent creation, or a team wants a rule instead of an approval for each plan.
