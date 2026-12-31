# ADR-023. One trace per audit, alerts from the state, evidence that expires

**Status:** Accepted for implementation, 2026-12-31. Implements the retention of [ADR-011](adr-011-evidence-identity-retention.md).

## Context

An audit takes from minutes to days, survives restarts and is worked on by several processes. An operator has to see where it is, learn that
something is stuck, and trust that telemetry does not carry source code out. Evidence was never removed.

## Options

- **Trace:** a trace per task with links, or one trace per audit. Tools show one trace far better than links. Chosen: one, with its first
  span stored in the run.
- **Alerts:** rules in a monitoring system that every operator writes, or a closed list in the product. The product knows what "stuck" means.
  Chosen: a list computed from the state, published as a metric; the notification belongs to the monitoring.
- **Expired evidence:** delete row and file, or the file only. Without the row nobody can tell removed evidence from lost evidence. Chosen: the
  row stays, the API answers 410.

## Decision

1. The first span ends at once and is the parent of all stages. The request that asked for the audit is linked, not a parent.
2. Spans and metrics hold identifiers, closed lists and numbers. An error is named by its type. Labels of metrics never hold a repository.
3. External servers do not get our trace identifiers. A database call outside any work is not recorded: it is polling.
4. Alerts are a pure function of `/system/state`. Portal, API, log and metric show the same list.
5. The Host removes evidence every hour, in a transaction for each file. The evidence of the last occurrence stays while a finding is
   open, accepted or hidden. A file written in the last day stays, because its row can still be on the way.
6. A file without a row is not removed: with a wrong database the Host would delete everything.

## Consequences

- A long audit is a trace whose spans arrive over days. Some tools close a trace earlier and show it in parts.
- A failed transaction can leave a file without a row for good.
- A Host that does not run raises no alert. Its health has to be watched from outside.

## Revisit when

There is more than one Host (#47), notifications are sent by AuditMesh (#42), or a legal retention requirement appears.
