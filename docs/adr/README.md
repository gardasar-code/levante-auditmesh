# Architecture decisions

A decision is recorded when it is expensive to change or when a later reader would ask "why". Each record has the context,
the alternatives, the decision, its consequences and the conditions for revisiting it. An accepted record is not rewritten:
a new one supersedes it.

| ADR | Decision | Status |
|---|---|---|
| [001](adr-001-engineering-conventions.md) | Repository engineering and release conventions | Accepted, .NET part superseded by 012 |
| [002](adr-002-modular-monolith.md) | Modular monolith with a separate execution boundary | Accepted |
| [003](adr-003-platform-and-versions.md) | Platform, toolchain and versions | Accepted, .NET part superseded by 012 |
| [004](adr-004-postgresql-queue-and-quartz.md) | PostgreSQL as the only store, its own queue, Quartz for time only | Accepted |
| [005](adr-005-snapshots-and-graph.md) | Immutable snapshots and a typed dependency graph | Accepted |
| [006](adr-006-agent-providers.md) | Agent providers and their lifecycle | Accepted |
| [007](adr-007-execution-sandbox.md) | Execution sandbox and egress | Accepted |
| [008](adr-008-shared-access-and-contracts.md) | One authorization pipeline for REST, portal and MCP | Accepted |
| [009](adr-009-portal-and-identity.md) | Portal stack, sessions and identity | Accepted |
| [010](adr-010-aspire-and-compose.md) | Aspire for development, Compose for delivery | Accepted |
| [011](adr-011-evidence-identity-retention.md) | Evidence, finding identity and retention | Accepted |
| [012](adr-012-net-11.md) | .NET 11 as the target platform | Accepted |
| [013](adr-013-infrastructure-project.md) | A project for untrusted input and processes | Accepted |
| [014](adr-014-approval-of-external-context.md) | External context is approved in the settings and collected before the analysis | Accepted |
| [015](adr-015-executor.md) | The executor: named recipes, measured isolation, a gateway that keeps the credential | Accepted |
| [016](adr-016-regression-tests.md) | A regression test supports a finding and never decides | Accepted |
| [017](adr-017-budgets-and-circuit-breaker.md) | A call is reserved before it is made, and a refusal of a provider stops everybody | Accepted |
| [018](adr-018-versions-of-agents.md) | Another version of an agent is a new image that passed a rehearsal | Accepted |
| [019](adr-019-consent-to-real-agents.md) | A real agent needs the consent of the installation | Accepted |
| [020](adr-020-writing-through-mcp.md) | Writing through MCP needs a grant for each tool; tokens of an authorization server | Accepted |
| [021](adr-021-management-in-the-portal.md) | Every setting has one owner; the portal keeps schedules of operators and can only stop external servers | Accepted |
| [022](adr-022-delivery-with-compose.md) | Delivery: three images, secrets in files, one service with the engine | Accepted |
| [023](adr-023-observability-and-retention.md) | One trace per audit, alerts from the state, evidence that expires | Accepted |
| [024](adr-024-evaluation.md) | Quality is measured on labelled synthetic code only | Accepted |
| [025](adr-025-releases.md) | A release is tried out completely before anything is published | Accepted |
| [026](adr-026-publishing-issues.md) | A person approves the exact texts, an outbox writes them once | Accepted |
| [027](adr-027-comparisons.md) | Comparisons use the same repositories on both sides | Accepted |
| [028](adr-028-people-and-mcp-clients.md) | The yes of a person is given outside the client; what the MCP server offers | Accepted |
| [029](adr-029-facts-of-compilers.md) | Facts of compilers help an agent and prove nothing | Accepted |
| [030](adr-030-webhooks-and-notifications.md) | An event reports a commit, a message reports a state | Accepted |
| [031](adr-031-issue-trackers.md) | Trackers get what was approved, and their answers are not trusted | Accepted |
| [032](adr-032-static-analysis-alerts.md) | Alerts of other tools are hints for the current code | Accepted |
| [033](adr-033-changes-of-contracts.md) | A program compares the descriptions of a contract | Accepted |
| [034](adr-034-scale-out.md) | Further processes only take work, and only when they see the same schema, files and time | Accepted |
| [035](adr-035-further-providers.md) | A model server can answer, and every provider says what it cannot do | Accepted |
| [036](adr-036-repairs.md) | An agent writes a repair, a test checks it, people publish and merge it | Accepted |
| [037](adr-037-context-sources.md) | Three kinds of external context, each with its own limits and an end of the approval | Accepted |
| [038](adr-038-opencode.md) | OpenCode asks own models, and the gateway lets it ask once | Accepted |
| [039](adr-039-questions-and-answers.md) | Questions and answers of agents are kept for administrators when an installation wants it | Accepted |
