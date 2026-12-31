# ADR-019. A real agent needs the consent of the installation

**Status:** Accepted for implementation, 2026-12-31. Replaces item 7 of [ADR-006](adr-006-agent-providers.md) and adds to
[ADR-017](adr-017-budgets-and-circuit-breaker.md).

## Context

Since the executor and both adapters exist, an audit can use a real agent. It sends source code to a vendor and costs money. The settings of a
workspace are imported by people who own repositories, not by those who own the account and the contract with the vendor.

## Options

- **The settings of a workspace are enough.** One changed word sends code to a vendor.
- **A question before every run.** Schedules have nobody to answer.
- **The installation names the agents it allows, the workspace chooses among them.** Chosen.

## Decision

1. `Agents:Enabled` of the Host is empty by default. An agent that is not in it is not registered. The settings may name it, but the run is
   blocked before anything is read by an agent.
2. A missing recipe, credential or isolation blocks the run too. Neither the fake agent nor another vendor takes over.
3. An executor that is starting or has stopped is something else: the calls wait with a growing pause and go on by themselves. These calls
   never reached an agent, so they are not in the history and cost no budget and no attempt.
4. Tests and CI use the real programs with an invented provider. No test calls a model.

## Consequences

- Enabling an agent takes a restart of the Host.
- The consent is for an installation and not for a repository. Repositories with different rules need separate installations.
- A question that was interrupted is asked again. The first answer may have been paid for.

## Revisit when

One installation has to serve repositories with different rules about vendors.
