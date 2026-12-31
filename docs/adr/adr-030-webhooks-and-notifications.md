# ADR-030. An event reports a commit, a message reports a state

**Status:** Accepted for implementation, 2026-12-31.

## Context

A schedule finds a defect hours after the merge. A git server can tell about a new commit at once, and other people want to hear about the
result where they already are. Both open a door: strangers can send events, and a chat has more readers than the portal.

## Options

- **What an event decides.** Repository, profile and budget, or only the commit. Chosen: only the commit. The rest comes from the settings.
- **What a repeated event is.** The same delivery id, or the same commit. Servers send again with new ids. Chosen: webhook, change and commit.
- **Which commit is read.** The head of the branch when the audit starts, or the reported one. Chosen: the reported one, if its branch has it.
- **What an audit of a proposed change does to findings.** Open and resolve them, or only report. Chosen: only report. The change may never be
  merged, and two changes at once would close findings of each other.
- **Where messages come from.** Written by the code that changes something, or found by looking at the state. Chosen: the state. Nothing is lost
  between a change and its message, and no other part knows about messages.
- **What a message says.** Titles of findings, or numbers with a link. Chosen: numbers. The link asks for the rights of its reader.

## Decision

1. `POST /hooks/{workspace}/{webhook}` is the only address without a token. The signature over the raw bytes is checked before anything is parsed
   or written. An unknown address and a wrong signature get the same answer.
2. From an event come the project, the target branch, the number of the change and the commit. The name of the git reference is built from the
   number. Texts and addresses in the event are never read.
3. The actor is `webhook/{id}`: an operator with one repository. The usual command starts the audit, so budget, policy, queue and the audit
   trail are the usual ones.
4. The commit has to be a part of its branch or change. Otherwise the task is repeated: servers can report before the commit can be fetched.
5. An audit of a proposed change checks the units with changed files against the common ancestor with the target branch. Its results are only
   in its report. It runs no tests, because a stranger may have written them.
6. A newer commit cancels the unfinished audit of the older one of the same change or branch.
7. Copies of the project and drafts are ignored by default. A webhook has a number of audits a day and can have a smaller budget.
8. Messages wait in an outbox with a lease and at most six attempts. A target gets only what happened after it was switched on.
9. A receiver has to be allowed by the installation. Its address is checked after the name is resolved, and redirects are not followed.

## Consequences

- An event of an older commit that arrives for the first time after a newer one cancels the audit of the newer one.
- A change that goes back to an earlier commit is not audited a second time.
- Every new commit of a change checks all its units again.
- Contracts with other repositories are not checked for a proposed change.
- The older token of GitLab proves the sender but not the content, and has no protection from repetition except the commit itself.
- A stopped Host tells nothing. This stays the work of the monitoring.

## Revisit when

Results are wanted as a comment or a check of the change itself, or one installation gets events faster than the queue can take them.
