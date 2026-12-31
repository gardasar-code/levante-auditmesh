# ADR-028. The yes of a person is given outside the client

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-020](adr-020-writing-through-mcp.md) and replaces its third point for tokens
with approvals.

## Context

ADR-020 gives a client the right to a tool, and the client itself is expected to ask its user. Some clients run without a person, and one
that was misled by the text it reads can say "the user agreed". The protocol also moved on: its revision 2026-07-28 has no sessions, lets a
server ask back, and has extensions for long tasks. Older clients stay in use for years.

## Options

- **Where a person agrees.** In the client, with elicitation: it is comfortable, but the answer comes from the program that wants the
  permission, and only some clients can do it. In the portal, under another name. Chosen: the portal. The newest clients can only send the
  person there.
- **What an approval covers.** A time window, a kind of tool, or one request. Chosen: one request with its exact content.
- **Long audits.** The extension Tasks, or the id of the audit. `start_audit` returns the id at once and the audit lives in the database, so a
  task would be a second state of the same thing. Chosen: the id.
- **Clients that only start processes.** A second server that reads the database, or a bridge that passes messages on. Chosen: the bridge.
  Rights, limits and the audit trail stay in one place.

## Decision

1. `ApprovalTools` of a token names the tools that need a yes for each call. The request is written to the database with the caller, the
   command, the idempotency key and the hash of its content. Nothing else is done.
2. The client gets an answer in words: nothing was done, a person has to approve it, repeat the same call. This works in every revision. An
   audit without a person therefore waits or fails, and never goes on by itself.
3. A request waits for one hour. An approval is good for 15 minutes and for one execution. After that a new key is needed. A refusal is final.
4. Whoever asked cannot decide. The person needs the right of the command itself and the whole workspace. There is no tool of MCP for it.
5. A token with `ApprovalTools` belongs to a program. In REST it can change only what its tools change, with the same approvals. Otherwise the
   program would take the other door.
6. A client with revision 2026-07-28 that can open addresses is given the address of the portal. Its answer "accepted" means that the page
   was opened: only the database says whether the request was approved.
7. Forms are never used. A secret typed into one would go through the client and its model.
8. The server offers tools, resources, prompts and completion. It does not offer subscriptions, lists that announce changes, tasks, sampling
   or roots, and a test compares what it offers with this list.
9. The bridge sends the token only over TLS or to this machine, follows no redirects and writes nothing but messages to its output.
10. During an audit nobody answers an external server. If it asks for a person, a model or files, the question is denied, and the audit
    names the gap.

## Consequences

- A person has to look into the portal within an hour. There are no notifications yet.
- A client has to repeat its call. One that does not read the answer never gets its audit.
- Everybody with the right and the whole workspace can decide. There is no rule for two persons.
- Requests stay in the database, with the text a client wrote. Values that look like secrets are removed from it.

## Revisit when

Clients show the state of a task to their users, a subscription reaches clients reliably, or approvals need more than one person.
