[Русский](api.ru.md) | **English**

# API and reports

The REST API is described by [OpenAPI](../api/openapi.v1.json); a running Host serves the same document at `/openapi/v1.json`. Every
request except `/api/v1/system` and the health checks needs [an access token](access.md).

```bash
curl -H "Authorization: Bearer $TOKEN" -H "Idempotency-Key: $(uuidgen)" -H "Content-Type: application/json" \
  -d '{"mode":"incremental"}' http://127.0.0.1:8080/api/v1/workspaces/shop/runs
```

| Path under `/api/v1/workspaces/{workspace}` | What it gives |
|---|---|
| `/` | Repositories, groups, schedules, agents to choose from |
| `/overview`, `/repositories` | The state in numbers for the last `days`; every repository with its last audit |
| `/runs`, `/runs/{id}` | Audits; one audit also has its budget, how far every stage is and what a waiting one waits for; `POST /runs` starts one, `/resume` continues a blocked one, `/finish` ends it with the answers it has, `/cancel` throws them away |
| `/runs/{id}/tasks`, `/units`, `/coverage` | Work of the run, what was checked and what was not; `/coverage` groups the units without a result by reason; `/units?file=<part of a path>` says whether a file was checked |
| `/runs/{id}/statements` | What the agents said and what the check made of it; `status=inconclusive` lists what could not be decided |
| `/runs/{id}/tasks/{task}/attempts` | Every attempt of one step and why it failed |
| `/runs/{id}/graph` | [Links between repositories](graph.md); `changed=<repository>` adds the consumers a change can reach |
| `/runs/{id}/context` | Questions to [external sources](context.md) and their results |
| `/runs/{id}/alerts` | What the audit did with the results of [static analysis tools](alerts.md) |
| `/approvals`, `/approvals/{id}/decision` | [Requests of programs](mcp.md#with-the-approval-of-a-person) that wait for a person |
| `/trends` | The last `days` and the period before them, over repositories checked completely in both |
| `/runs/{id}/usage`, `/runs/{id}/executions` | Calls and tokens; every call on its own |
| `/runs/{id}/executions/{call}/exchange` | What the agent was asked and what it answered. For administrators, when the installation [keeps it](monitoring.md#questions-and-answers-of-agents) |
| `/runs/{id}/comparison/{baseRun}`, `…/report` | The audit and an earlier one over the repositories of both; the same as Markdown |
| `/runs/{id}/report` | The report, `format=json`, `markdown` or `sarif` |
| `/findings`, `/findings/{id}` | [Findings](findings.md) with evidence and history; `text` searches title and rule, `sort=severity` puts the most severe first, `run=<id>` shows what one audit confirmed; `/triage` records a decision, `/recheck` starts a full audit of its repositories |
| `/artifacts/{sha256}` | An evidence file or a report by its hash |
| `/schedules` | Schedules with their next moments and last audit. `PUT` and `DELETE /schedules/{id}` change those of operators, `/pause` works for all, `/schedules/preview` tries an expression |
| `/connections` | [External sources](context.md) and what is approved; `/{id}/probe` asks what a server offers, `/{id}/suspend` stops it. For administrators |
| `/publications`, `/publish-targets`, `/findings/{id}/issues` | [Issues in a tracker](publishing.md): a plan, its approval, the deliveries |
| `/findings/{id}/patches`, `/patches/{id}` | [Repairs](repairs.md): request, change, `/approve`, `/withdraw`, `/retry` |
| `/alerts` | [Uploads of static analysis tools](alerts.md): `POST` a SARIF file, `GET` the list |

`/api/v1/providers` says which agents are enabled and can be called, their limits, and why calls are held back. Administrators also get today's use, `POST /providers/{id}/update` and `/rollback`,
and `/api/v1/system/state`, `/access` and `/audit-trail`. The answer `202` of an update means that the executor has the request.

## Rules

- **Commands need `Idempotency-Key`.** The same key with the same request returns the first answer. With another request it is `409`.
- **A decision names the version it is based on.** If somebody was faster, the answer is `412`: read again and decide again.
- **Lists have pages** of 1 to 200 items, 50 by default. Follow `nextCursor` until it is `null`.
- **An error is a problem document** (`application/problem+json`). An object outside your rights looks like a missing one: `404`.
- A run or a finding is visible only with rights for **all** its repositories. The graph shows the links you may see.
- A request can have at most 256 KB. An unknown field is an error.

## Reports

Every finished run has a report in JSON, Markdown and [SARIF](publishing.md#sarif). It is written once: a later decision about a finding does not change it.

- It names the exact commits, what was not checked and why, and what the agents claimed without proof.
- The list `artifacts` holds SHA-256 and size of every evidence file. Check a downloaded file with `shasum -a 256`.
- **Usage is only what a provider reported.** What it did not report is `null` in JSON and "unknown" in Markdown. Prices are never estimated.
- Reports retell source code. Protect them like the repositories. They are kept for [180 days](monitoring.md#retention), then the answer is `410`.
- Texts in Markdown are escaped: no links, pictures, HTML or mentions from the audited code. Files are always sent as downloads.
