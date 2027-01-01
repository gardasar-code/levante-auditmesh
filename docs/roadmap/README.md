[Русский](README.ru.md) | **English**

# Roadmap

Tasks and their dependencies live in GitHub: [dependency map](https://github.com/gardasar-code/levante-auditmesh/issues/52), [milestones](https://github.com/gardasar-code/levante-auditmesh/milestones). This page is a
short overview. The order follows dependencies and promises no dates.

| Milestone | Issues | Content | Done when |
|---|---|---|---|
| [P0-A — Foundation](https://github.com/gardasar-code/levante-auditmesh/milestone/1) | #1–7 | Conventions, decisions, deterministic build, CI, Aspire topology, security contracts, fixtures | A clean build, the AppHost starts and credential-free CI passes |
| [P0-B — Synthetic vertical slice](https://github.com/gardasar-code/levante-auditmesh/milestone/2) | #8–21 | Persistence, scheduling, snapshots, fake discovery and verification, findings, graph, REST, portal, MCP | A reproducible end-to-end audit without paid AI (#21) |
| [P0-C — Secure agent execution](https://github.com/gardasar-code/levante-auditmesh/milestone/3) | #22–28 | Trusted executor, sandboxes, Codex and Claude adapters, versions, budgets | Isolation and adapter contracts hold under adversarial tests (#28) |
| [P0-D — Deployable MVP and pilot](https://github.com/gardasar-code/levante-auditmesh/milestone/4) | #29–37 | Complete portal and MCP, Compose delivery, observability, evaluation, release dry run | The owner accepts a report-only pilot (#37) |
| [P1 — Integrations and quality](https://github.com/gardasar-code/levante-auditmesh/milestone/5) | #38–46 | SARIF, issue publishing, webhooks, deeper semantic analysis | #46 |
| [P2 — Scale and controlled fixes](https://github.com/gardasar-code/levante-auditmesh/milestone/6) | #47–51 | Workers, more runtimes, approved fix proposals | #51 |

What is proven and what is not: [Is the MVP ready?](mvp-readiness.md), [Are the integrations ready?](p1-readiness.md), [Are scale and repairs ready?](p2-readiness.md)

## Risks

- Isolation of real agents is not proven until P0-C. Before that only fake agents run.
- A passing synthetic slice shows that the pipeline works, not that models find defects. The [evaluation](../development/evaluation.md) measures it. With one local model the targets are [not met](../development/evaluation.md#results); commercial agents were not measured.
- Command-line agents change their output format. Adapters rely on contract tests per version (#23, #24).
