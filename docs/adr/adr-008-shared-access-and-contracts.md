# ADR-008. One authorization pipeline for REST, portal and MCP

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

The same finding is visible through three interfaces. If each has its own check, one of them will be weaker.

## Alternatives

- **Policies in each adapter.** Natural for ASP.NET Core, but duplicated for MCP and easy to forget on a new endpoint.
- **An authorization check in the use case.** Chosen; adapters only establish who is calling.

## Decision

1. An adapter authenticates the caller and builds an **access context**: actor, role, workspaces, optional repositories and
   channel. A use case cannot be called without it.
2. Viewer reads. Reviewer also triages. Operator also starts and cancels runs and changes schedules. Admin also manages
   providers, connections and policy. A role is limited to the granted workspaces.
3. **An object outside the scope looks the same as a missing one**, in REST and in MCP, including counts and graph edges.
4. Every command carries an idempotency key. A change of an existing object also carries its expected version. Every
   accepted and denied command is recorded with its actor.
5. REST is versioned in the path, described by OpenAPI, returns problem details and pages by cursor.
6. MCP uses the official C# SDK over Streamable HTTP at `/mcp` in stateless mode. The SDK negotiates the protocol revision;
   the documentation lists the revisions that are really tested. Tools the caller may not use are absent from the list and
   are checked again on the call.
7. MCP write tools do not exist by default. They need a server setting **and** a role. Sampling, roots and protocol logging,
   deprecated in the protocol, are not used.
8. Starting an audit returns a run id. The MCP request does not stay open, and cancelling it does not cancel the run.
9. **Outgoing** MCP connections are a different subsystem: off by default, approved one by one with a stored digest of the
   discovered tools. A changed description or schema suspends the connection. Caller credentials are never passed on.

## Consequences

- Use cases are testable without HTTP, and a parity test can compare the interfaces.
- "Not found" for a forbidden object makes support harder. The audit trail has the real reason.

## Revisit when

Permissions per object are needed that roles and scopes cannot express.

## Follow-up

#6 (contracts), #17 (REST), #18 and #30 (MCP server), #20 (MCP gateway).
