# ADR-006. Agent providers and their lifecycle

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

Audits will use command-line agents from different vendors. Their flags, output and limits change between versions, and
they use accounts with their own terms.

## Alternatives

- **Model APIs only.** Predictable, but excludes the subscription-based tools the product has to support.
- **Call a CLI directly from use cases.** Ties the domain to one vendor's output.
- **A provider port with capabilities, an adapter per CLI, a fake for tests.** Chosen.

## Decision

1. The port has two operations: probe capabilities, and execute a request that returns a stream of typed events. Events
   never change domain state directly.
2. The request names the exact provider, model and version, prompt and schema versions, snapshots, allowed tools and limits.
   What the provider does not report is stored as unknown, not guessed.
3. Failures have a fixed taxonomy: unavailable, authentication, quota, rate limit, refusal, timeout, malformed output,
   cancelled. Quota defers the run, authentication blocks it, malformed output never becomes a finding.
4. Every stage and unit gets a new session. The verifier does not see the reasoning of the candidate's author.
5. The CLI version is **pinned** by default. An update is installed aside, checked, switched atomically and can be rolled
   back; a running audit keeps its version.
6. Accounts are used only through officially supported login, with a credential dedicated to AuditMesh. No host home
   directory, keychain or personal session is mounted. A fallback to another provider needs approval for that data and is
   not a way around a quota or a refusal.
7. Until the sandbox of ADR-007 exists, the only registered provider is the fake one.

## Consequences

- Each supported CLI version needs recorded output fixtures.
- Which account types may be used is decided by the operator's organization. The documentation names the modes, it does not
  grant permission.

## Revisit when

A vendor offers a stable protocol that replaces parsing of CLI output.

## Follow-up

#13 (port and fake), #23 and #24 (adapters), #26 (budgets), #27 (versions).
