# ADR-027. Comparisons use the same repositories on both sides

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-011](adr-011-evidence-identity-retention.md) and
[ADR-021](adr-021-management-in-the-portal.md).

## Context

"Fewer open findings than last month" can mean that defects were repaired. It can also mean that a repository was removed, that an audit
ended halfway or that nobody checked anything. A number without its basis invites the wrong conclusion, and a chart does so faster.

## Options

- **Basis of a comparison:** everything there is on each side, a rate such as findings per repository, or only what both sides checked. A rate
  still moves when a large repository joins. Chosen: only what both sides checked, and the rest is named.
- **Where history comes from:** a table of daily numbers, or the events of findings and audits. Daily numbers would have to be recalculated
  after a correction and would not know the rights of a reader. Chosen: the events, which are never deleted.
- **Saved filters:** on the server, or in the browser. The address of a page already is the filter, and it can be sent to a colleague. Chosen:
  the browser. The server keeps nothing about what a person looks at.

## Decision

1. Two periods have the same length, one right after the other. Their numbers are about repositories with a complete audit in **both**. When
   there are none, there is no comparison.
2. Every repository has a state in each period: checked completely, only in part, not in the period but earlier, or never. The four are never
   merged into one number.
3. The course over time covers all repositories the reader sees. Every point says how many of them were checked recently, earlier or never,
   and the three always have the same sum.
4. Two audits are compared over the repositories of both. The state of a finding is the one after the last event before the end of each audit.
   Absence in a later audit is not a repair.
5. A link with an unknown side is compared only when both audits had the same repositories. Otherwise a new scope would look like a new link.
6. The reader has to see all repositories of both audits. The download is made from the same answer at the moment of the request and is not
   stored.
7. Files expire, rows stay. A comparison needs only rows, so it gives the same answer after the reports are gone.
8. Nothing is counted by person: neither who wrote code nor who decided.

## Consequences

- A new installation shows no comparison until each of two periods has a complete audit.
- The severity of an old point is the severity of today. Its history is not recorded.
- All findings of the compared repositories are read for each request. That is enough for tens of thousands.
- Saved filters do not follow a person to another browser.

## Revisit when

The request for trends becomes slow, or teams ask for shared filters.
