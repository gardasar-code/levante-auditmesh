# ADR-037. Kinds of external context

**Status:** Accepted for implementation, 2027-01-01. Extends [ADR-014](adr-014-approval-of-external-context.md).

## Context

External MCP servers could only be asked about contracts between repositories. Decisions of the team and an index of the code would help with
ordinary files too. An index has to be told which commit and directory is meant, and that is more than the name of a contract. Every new
source also needs somebody who has looked at its license, its version and what it learns.

## Options

- **A. Where sources come from.** A public registry with installation, a list of products in the code, or servers that the operator describes.
  Chosen: servers of the operator. A list of products would promise something that nobody has tested, and an installed package runs foreign
  code.
- **B. What a server may be told.** The same for all, or depending on what it knows. Chosen: three kinds with a closed list for each.
- **C. Who asks.** The agent while it works, or the audit before the analysis. Chosen: the audit, as in ADR-014.
- **D. How long an approval holds.** Until something changes, or until a day. Chosen: both. A description can stay the same while the owner of
  the server or the license changes.

## Decision

1. A server has a kind: `schemas`, `documentation` or `code`. The kind decides which placeholders exist. Only `code` knows commits and
   directories, and there is no placeholder for source code.
2. The new kinds cannot be enabled without `version`, `license`, `approvedUntil` and `repositories`. For `schemas` they are optional, so
   existing settings keep working.
3. The settings are the registry. Nothing is searched for, downloaded or installed, and AuditMesh recommends no server.
4. An approval covers the address, the kind, the version of the server, the digest of the description, the arguments and the repositories. Any
   difference between a run and the current settings, or the end of the approval, means that nothing is asked. The run is partial then.
5. Every server has a credential of its own. The settings are refused when two addresses share one, in any workspaces.
6. Questions about files are asked once per repository, or once per directory, and never once per file. So their number stays small.
7. The answers reach the agent as data, with a text that says what they are worth. The questions without answers stay exactly as they were. The
   verifier gets nothing.
8. Every kind passes the same tests against synthetic servers, and the [review](../security/context-sources.md) has a list for real ones.

## Consequences

- Somebody has to renew an approval, or audits become partial.
- The version is what the server says about itself. A server that lies about it is not noticed; a changed description is.
- An index of another commit cannot be recognized. The agent is told that answers can be outdated.
- `approvedUntil` ends at midnight UTC.

## Revisit when

- a real product was reviewed and tested by somebody, and others want to use the result;
- the number of questions per directory is too large for repositories in use.
