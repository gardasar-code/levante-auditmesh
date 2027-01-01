[Русский](p2-readiness.ru.md) | **English**

# Are scale and repairs ready?

**Not signed off.** The owner decides (#51). This page lists what is proven for P2, by what, and what is not. The [MVP](mvp-readiness.md)
and the [integrations](p1-readiness.md) under it are not signed off either.

## The promises of P0 and P1 still hold

`GuardedActionsTests` uses an external index of the code, a repair, a tracker and messages in one workspace and checks:

- a patch and a plan of issues exist, and nobody outside has heard of either,
- the approval of a repair does not publish an issue, and the other way round,
- text that an external source planted is in no branch, request, issue or message,
- the branch of the people and the audited repository are as they were,
- the same state once more gives no second finding, issue, branch or request.

`UpgradeTests` installs an earlier release from its own files, audits, decides about a finding, upgrades and goes back. From P0 and from P1
the report, the evidence and the decision are the same afterwards, and the next audit finds no duplicates.

## Nothing that writes is on by default

`SettingsTests` reads the smallest settings and the example: no repair, no target for issues, no receiver, no external source, no agent that
costs money. Settings of P1 give no new right. After an upgrade the same is asked of a real installation.

Changes for those who tried a version before:

- Two addresses of external context can no longer share a credential.
- `GET /api/v1/providers` has `kind` and `gaps` instead of `structuredOutput` and `usage`. Nothing else was removed from the API.

## Every criterion of P2

| Issue | Criterion | Evidence |
|---|---|---|
| #47 Workers | Load and failures with the environment named; nothing twice after a crash; isolation, limits and cancellation; upgrade and way back | [Measured](../operations/scaling.md#measured), `WorkerTests`, `QueueTests`, `LifecycleTests`, `UpgradeTests` |
| #48 Providers | A new adapter passes the common contract with a made-up credential; no provider replaces another; gaps are visible | `AgentTests`, `PipelineTests`, [ADR-035](../adr/adr-035-further-providers.md) |
| #49 Repairs | Refusal without the right; one commit, tested in isolation, can be taken back; a moved branch stops it; people merge | `RepairTests`, `PatchBuilderTests`, `RegressionTests`, `AccessMatrixTests`, [review](../security/remediation.md) |
| #50 External context | Review of threats and license for each kind; a change needs a new approval; withdrawal, sent data and retention; no shared credential | `ContextSourceTests`, `SettingsTests`, [review](../security/context-sources.md) |

## Threats

Before this gate a second reviewer, an AI agent without knowledge of the change, read the code of P2. It found no critical defect, and seven
smaller ones, which are [corrected and tested](../security/remediation.md#second-review). It ran nothing and did not read everything. **No person has reviewed
the repairs yet.**

## Measured limits

| | Measured | Not a promise, because |
|---|---|---|
| Queue | 136.8 tasks of 200 ms per second with 32 slots, 217.3 with 64, none executed twice | The tasks only waited |
| Processes | 4 with 2 tasks each, 24 audits in 17.7 s while 6 processes were killed, nothing lost or doubled, a takeover after 15.1 s at the longest | All on one machine, synthetic code, fake agent |
| Quality | Precision 100 % (30 of 30), recall 58.8 % (30 of 51), 126 units checked. The same as for P0 and P1 | It tests the chain, not a model |

The measurements ran on macOS with an ARM processor of 18 cores, 68 GB of memory and PostgreSQL 18.7 in Docker.

## Delivery

A dry run of the [release](../operations/releases.md) from commit `b74d518` passed on 1 January 2027 on macOS with an ARM processor: three images
with lists of components and a scan without a known vulnerability that has a fix, copying into a registry that lived only for the test, a new
installation from the files of the release, a backup, an upgrade from releases of P0 and P1, and the way back. Copying the same release twice failed
there at first, because Docker on macOS can see a part of a file that was just written. The script stopped as it should; now it looks again before it gives up.

Nothing was published. Provenance, the registry of GitHub and a draft release have never run: they need permission.

## Not proven

| Gap | What it needs |
|---|---|
| Repairs written by a model, and repairs in a real GitHub or GitLab project | Consent to an agent and a budget, a private project for trials |
| Workers on several machines, a common network directory | Machines |
| A model server other than LM Studio, a real source of documents or code | Your server, and the [review](../security/context-sources.md) of it |
| More than the measured load, long operation | Measurements |
| Everything under "Not proven" for the [MVP](mvp-readiness.md#not-proven) and [P1](p1-readiness.md#not-proven) | See there |

## What the owner has to do

1. Decide the points of the [MVP](mvp-readiness.md#what-the-owner-has-to-do) and of [P1](p1-readiness.md#what-the-owner-has-to-do) first.
2. Have a person review the [threats of repairs](../security/remediation.md).
3. Decide whether `repair.publish` may be used, and for which project first.
4. Accept or refuse P2 in #51. Publication of a release is a separate decision.
