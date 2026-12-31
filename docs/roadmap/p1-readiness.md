[Русский](p1-readiness.ru.md) | **English**

# Are the integrations ready?

**Not signed off.** The owner decides (#46). This page lists what is proven for P1, by what, and what is not. The
[MVP](mvp-readiness.md) under it is not signed off either.

## The promises of the MVP still hold

`CombinedTests` switches on messages, a tracker, alerts and contracts in one workspace and checks:

- only what the verifier has confirmed is a finding,
- the files of the audited repositories are the same before and after,
- nothing is written to the tracker before the approval, and then exactly the approved text,
- a message holds numbers only; the text of an alert reaches neither a message nor an issue,
- the same state once more gives no second finding and no second issue.

All tests of the MVP run together with those of P1 in every pull request.

## Every criterion of P1

| Issue | Criterion | Evidence |
|---|---|---|
| #38 SARIF, outbox | SARIF fits the schema; a lost answer makes no duplicate; a plan writes nothing; approval in scope | `SarifReportTests`, `IssueTextTests`, `PublicationTests` |
| #39 Trends | The same repositories in both periods; partial and stale told apart; export in scope; no ranking of people | `HistoryTests`, `LinkChangesTests`, `AccessMatrixTests`, browser tests |
| #40 MCP extensions | Old and new clients; the audit outlives the connection; an approval expires; no secrets asked; nothing advertised that is missing | `McpApprovalTests`, `McpBridgeTests`, `CommandExecutorTests` |
| #41 Facts of compilers | Right and wrong examples; fixed to versions; a gap for what is not understood; no network and nothing executed | `CSharpAnalyzerTests`, `CodeModuleTests`, `CodeFactsTests` |
| #42 Webhooks, messages | Forged and repeated events; the exact commit; messages without details, with retries; no change outside | `SignedMessageTests`, `WebhookTests`, `NotificationTests` |
| #43 Issues | Stand-in servers only; repetition is safe; no source or secret; an actor for every change; a missing right is visible | `PublicationTests`, `TrackerTests` |
| #44 Alerts | Duplicates and old versions; only the verifier confirms; refusals recorded; license, scope and egress reviewed | `SarifReaderTests`, `AlertTests`, `AlertApiTests`, [ADR-032](../adr/adr-032-static-analysis-alerts.md) |
| #45 Contracts | Compatible and breaking told apart on fixed commits; cycles and missing versions named; repeatable | `SchemaComparerTests`, `GraphTests`, `ContractTests` |

## Quality

The [evaluation](../development/evaluation.md) with the fake agent gives the same numbers at commit `78fa22b` as at the end of P0:
precision of the report 100 % (30 of 30), recall 58.8 % (30 of 51), correct code never reported, all 126 units checked.

This shows only that P1 broke nothing in the measured chain. The numbers say nothing about a model, and the targets,
precision 80 % and recall 70 %, are **unverified**.

## Delivery

A dry run of the [release](../operations/releases.md) from commit `78fa22b` passed on 31 December 2026 on macOS with an ARM processor:
three images with lists of components and a scan without a known vulnerability that has a fix, copying into a registry
that lived only for the test, a new installation from the files of the release, a backup, an upgrade and the way back.

Nothing was published. The workflow `Release` repeats this on Linux for every pull request that changes the delivery. Provenance,
the registry of GitHub and a draft release have never run: they need permission.

## Not proven

| Gap | What it needs |
|---|---|
| Any integration against a real service | A test project and tokens of your own, see the [limits](../operations/integrations.md) |
| That facts, alerts and compared contracts improve the findings | Consent to an agent and a budget |
| SARIF files of real tools, descriptions of real projects | Files that you may use |
| Everything under "Not proven" for the [MVP](mvp-readiness.md#not-proven) | See there |

## What the owner has to do

1. Decide the points of the [MVP](mvp-readiness.md#what-the-owner-has-to-do) first.
2. Try the integrations you need with a test project.
3. Accept or refuse P1 in #46. Publication of a release is a separate decision.
