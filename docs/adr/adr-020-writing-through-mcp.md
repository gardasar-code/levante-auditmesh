# ADR-020. Writing through MCP and tokens of an authorization server

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-008](adr-008-shared-access-and-contracts.md) and
[ADR-009](adr-009-portal-and-identity.md).

## Context

A client of MCP is a model that reads text from audited repositories. With the rights of a person it could be talked into spending their
budget or hiding a finding. Remote clients also expect to find out by themselves where to sign in, which a fixed token does not give.

## Options

For writing:

- **The role decides, as in REST.** A token of an operator, given to a client for reading, would also start audits.
- **Every call waits for a yes in the portal.** The strongest, but it is a second workflow with states and deadlines, and clients already
  ask their user before a tool that is not read-only.
- **An operator names the tools for each token.** Chosen.

For sign-in:

- **An authorization server inside AuditMesh.** Accounts, consent and keys are not what this product is about.
- **Accept tokens of an existing server and map the subject to a grant in the settings.** Chosen.

## Decision

1. Four tools write: `start_audit`, `cancel_audit`, `request_reverification`, `triage_finding`. They need three things at once:
   `Mcp:AllowWriteTools` of the Host, the name of the tool in `McpTools` of the token, and the role. Each is off by default.
2. The list is checked by the command executor and not by the adapter. A refusal is recorded like any other. A tool the caller cannot use
   is not shown.
3. The list limits only MCP. The same person keeps the rights of the role in REST and in the portal.
4. A new check of a finding is a full audit of its repositories. There is no cheaper path that would skip a part of the checks.
5. `/mcp` can be a protected resource of OAuth: it publishes its metadata, and checks signature, issuer, audience and time of a token. The
   audience is the exact address of `/mcp`. These tokens open nothing else, and they are never passed on.
6. The authorization server says who calls. What they may do is only in the settings: subject, role, workspaces, tools. The scopes
   `auditmesh:read` and `auditmesh:write` can only take away.
7. Access settings are read again when their file changes. Settings that are not valid let nobody in.
8. An approval of an external server has to hold when the question is asked, not only when the run was created.

## Consequences

- A client that shows no confirmation to its user can use its tools freely. The grant has to be given with that in mind.
- Every person of a remote client is a line in the settings. For a large team this will be too much work.
- The metadata address in the answer 401 is built from the request, so a proxy has to pass on the host name and the scheme.

## Revisit when

Clients act without a person and need a yes for each action, or groups of an identity provider have to become roles.
