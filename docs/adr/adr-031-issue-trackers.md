# ADR-031. Trackers get what was approved, and their answers are not trusted

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-026](adr-026-publishing-issues.md).

## Context

The outbox can write an approved issue once, but only into a stand-in. GitHub and GitLab have no idempotent creation, drop labels without an
error, answer "not found" when a right is missing, and let anybody write any text into a public project.

## Options

- **How to talk to them.** Libraries of the vendors, or a few requests of our own. Chosen: our own. Four operations are needed, and the way out
  already checks addresses, redirects and sizes.
- **How to find an issue again.** The search of the tracker, or its list. A search index is late, and a repeated attempt would write a second
  issue. Chosen: the list of issues of the own account, the newest first.
- **Whose mark counts.** Any issue with the mark, or only one the own account wrote. Chosen: the own account.
- **What a closed issue means for a finding.** It closes the finding, or it is only shown. Chosen: only shown. A person can close an issue for
  many reasons, and a finding is resolved by an audit or by a recorded decision.
- **Public projects.** Allowed like others, or refused unless the settings say so. Chosen: refused. The text retells private code.

## Decision

1. Before every write the project is read. A public one needs `allowPublic`. If a server does not say what it is, it counts as public.
2. Title and body are replaced. Labels are only added, so those of people stay. The state is changed only when the approved text asks for it.
3. When the tracker leaves out labels, the delivery is sent and says so.
4. "Not found" for an issue is believed only if the project and the list of issues can be read with the same credential. Then the issue
   counts as removed, and the next plan offers a new one. Nothing is created without an approval.
5. Every six hours the state of each issue is read. An issue that was closed while its finding still needs work is marked in the portal. The
   next plan names it when it would open the issue again.
6. A server that asks to wait is not called before the named moment, and waiting uses up no attempt. GitHub also says this with 403.
7. From an answer only numbers, states, labels and the address are used. Its texts are neither stored nor repeated in messages.
8. The credential is a file, one for each target. It is sent to the address of the settings only.

## Consequences

- A credential of GitHub has to belong to a user account, because an app has no account to compare with.
- The list is read back for at most 2000 issues of the account. An older issue is not found after the loss of the database.
- A project that is moved or renamed answers with a redirect, which is refused. After the settings are corrected the marks lead to the old issues.
- A tracker cannot be used as the place where findings are decided.

## Revisit when

A team wants decisions from its tracker, or another tracker is needed.
