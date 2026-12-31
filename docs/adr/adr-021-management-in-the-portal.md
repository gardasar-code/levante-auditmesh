# ADR-021. What can be managed outside the settings file

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-009](adr-009-portal-and-identity.md),
[ADR-014](adr-014-approval-of-external-context.md) and [ADR-018](adr-018-versions-of-agents.md).

## Context

The settings file is reviewed and versioned, but an operator who wants an audit next Friday, or has to stop a foreign server at night,
should not need a deployment. Everything that can be changed in two places can also contradict itself.

## Options

- **Everything in the portal, the file only for the first start.** Convenient, but nobody reviews an approval any more, and the file lies.
- **Everything in the file.** One truth, but a pause of a server waits for a deployment.
- **Each kind of setting has one owner, and the portal gets only what cannot widen access to code or money without a limit.** Chosen.

## Decision

1. **Schedules have an owner.** Those of the file are changed in the file, those of an operator through the API and the portal. Everybody
   with the right can pause both. When the file gets a schedule with the same id, the file wins.
2. A schedule of an operator names only repositories and groups of the settings. When one disappears, the schedule becomes inactive, and it
   works again when it returns.
3. A schedule of an operator starts audits at least 15 minutes apart, and a workspace has at most 50 schedules. A preview shows the next
   moments with the same code that plans them.
4. **An external server can be stopped by an administrator, at once and also for running audits.** The decision only takes away. What is
   approved stays in the file; the portal shows what a server offers now and prepares the lines for it.
5. A check of a server and a change of the version of an agent are commands of an administrator: idempotent and recorded.
6. **Agents belong to the installation.** A caller has one role, so an administrator of any workspace can change them. State, access and use
   of the providers are for administrators only.
7. The list of access shows names, roles and scopes, never hashes or subjects. Access itself is changed in the settings.
8. The audit trail shows an administrator the workspaces they have as a whole and the installation, nothing else.

## Consequences

- A backup of the settings file is not enough: schedules of operators are in the database.
- What the portal cannot know, it says: calls without a report, and that it does not know about backups.
- A command that was allowed and failed, for example an update the executor refused, is not in the audit trail. The executor keeps its own
  list of events.
- Workspaces with administrators who do not trust each other need separate installations.

## Revisit when

Repositories have to be added without a deployment, or one installation serves independent teams.
