# ADR-014. External context is approved in the settings and collected before the analysis

Status: accepted, [#20](https://github.com/gardasar-code/levante-auditmesh/issues/20). 31 December 2026. Extends
[ADR-008](adr-008-shared-access-and-contracts.md), item 9.

## Context

An external MCP server can explain a contract. It can also change a tool after somebody approved it, answer with orders for the model,
or lead the Host to an address inside the network. Somebody has to approve it, and the approval has to be recorded.

## Alternatives

- **Approval in the portal, stored in the database.** Convenient, but a second source of truth next to the settings file, and it needs a
  user interface and rights for a decision that is made rarely.
- **The agent calls the tools through a gateway.** Flexible, but text of a repository could then decide what is asked, and two units of
  one run could see different answers.
- **Approval by a digest in the settings, questions asked by the audit itself before the analysis.** Chosen.

## Decision

1. A server is off by default. The installation lists the allowed hosts, the settings of a workspace list the approved capabilities.
2. A capability is approved by the SHA-256 of its complete description. The command `discover` shows it. The settings are frozen in
   every run, so a run also records which version was approved. A different digest means that the capability is not called.
3. The questions are planned from the graph in the stage Plan. Their arguments come from a closed list of placeholders without source
   code. An agent has no tools.
4. The answers are redacted, stored as artifacts and given to the analysis as data. The verifier does not get them.
5. The connection goes to the checked address only: no redirects, proxies, cookies or other addresses named by the server. The client
   offers no sampling, roots or elicitation.
6. A missing answer is a gap of the run and never a silent success.

## Consequences

- An approval is a reviewed change of a file with history. A server that changes often is work for the operator.
- The number of calls is known before the first one. An agent cannot ask a follow-up question.
- The credential is read by the Host. It is separate from the credentials of git and of the providers.
- When the task is repeated after a crash, the questions are asked again; the limit counts one attempt.

## Revisit when

Agents in the sandbox of #22 need questions that cannot be planned, or approvals become frequent enough for a user interface.
