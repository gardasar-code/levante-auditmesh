[Русский](mvp-readiness.ru.md) | **English**

# Is the MVP ready?

**Not signed off.** The owner decides (#37). This page lists what is proven, by what, and what is not.

## Proven by tests that run in CI

| Promise | Evidence |
|---|---|
| A clean installation with Docker works by the documentation | `LifecycleTests`, `PilotTests`, with the files of a dry run of a release in the workflow `Release` |
| Aspire starts the same topology | `Tests.Aspire`; `ComposeTests` compares both descriptions |
| Planned and manual audits of .NET and TypeScript repositories survive restarts | `Tests.Integration/Queue`, `LifecycleTests` |
| Findings are checked independently, with exact commits, without duplicates | `Tests.Integration/Findings`, `PilotTests` |
| A contract between two repositories is checked from both sides | `ContractTests`, `PilotTests` |
| Portal, REST and MCP show the same with the same rights | `PilotTests`, `SliceTests`, `AccessMatrixTests` |
| Everyday work needs neither the database nor a command line | Browser tests of the portal. Exceptions: repositories, agents and approvals of external servers are in the settings file |
| External sources are asked only through approved servers | `Tests.Integration/Context` |
| Agents work in a sandbox without network, except one gateway | `Tests.Integration/Execution` |
| Backup, upgrade and the way back | `LifecycleTests` |
| No secrets in telemetry, logs and reports | `TelemetryTests`, `EvaluationTests`, `LifecycleTests` |

## Not proven

| Gap | What it needs |
|---|---|
| Quality of the findings. With a local model the targets, precision 80 % and recall 70 %, are [**not met**](../development/evaluation.md#results); stronger models were not measured | Consent to an agent and a budget, then the evaluation |
| Codex and Claude Code against their real services | An account and consent |
| An audit of real code. Only parts of this repository were audited, with a local model | The [pilot](../operations/pilot.md), steps 2 and 3 |
| Publication of a release | Permission, see [Releases](../operations/releases.md) |
| Sign-in through a browser at a real authorization server, MCP clients other than the official C# SDK | A try-out by hand |
| Load, long operation, a full disk of the database | Measurements |
| Rootless Docker, gVisor, Docker Desktop, Windows | Machines of that kind |

## What the owner has to do

1. Review and merge the pull requests from the bottom of the stack, see [stacked pull requests](../development/github-workflow.md#stacked-pull-requests).
2. Decide the open points of [ADR-007](../adr/adr-007-execution-sandbox.md): the machine for the executor.
3. Choose the agents, the budget and the thresholds of quality.
4. Accept or refuse the MVP in #37.
