[Русский](publishing.ru.md) | **English**

# SARIF and issues

> There is no adapter for a real tracker yet, only `fake`, which keeps the issues in memory. The way is complete, the last step is not.

## SARIF

Every new report also exists as SARIF 2.1.0: `GET /runs/{id}/report?format=sarif` or the button in the portal.

- Each repository of the audit is a `run` of its own. Paths are relative to its root.
- A finding is listed once. Its places in other repositories are `relatedLocations`.
- `baselineState`: `new`, `unchanged`, `updated` (open again), `absent` (resolved). A decision of a person is a `suppression`.
- What was not checked is in `toolExecutionNotifications`. An empty list of results does not mean that there are no defects.
- The file has no lines of source, no names of people and no addresses. Still, it retells the code.

## Issues

```yaml
publishTargets:
  - id: tracker
    kind: fake
    enabled: true          # false by default: plans work, approvals do not
    repositories: [orders-api, orders-web]
    minSeverity: medium
    labels: [audit]
```

A finding goes to a target only if **all** its repositories are listed there.

1. **Plan.** `POST /publications` with `{"target": "tracker"}` shows every issue as it would be sent. Nothing leaves the installation. Name
   `findings` to choose them yourself. Reviewers can do it.
2. **Approve.** Read the texts, then `POST /publications/{id}/approve` with the `contentHash` of the plan. Only administrators can do it, within
   24 hours.
3. **Look.** `GET /publications/{id}` shows every delivery.

| Delivery | Meaning |
|---|---|
| `pending` | Waits. With a reason: it was tried and will be tried again |
| `sent` | The issue is written, `/findings/{id}/issues` has the link |
| `superseded` | The finding changed after the approval. Make a new plan |
| `blocked` | A person has to correct a credential, a permission or the settings, then `/deliveries/{id}/retry` |
| `failed` | Six attempts without success, or the text was refused. `/retry` starts again |

- **One finding has one issue** in a target. The next plan updates it, or closes it when the finding needs no work. A new audit alone changes
  nothing.
- The last line of the body is a mark such as `<!-- auditmesh-finding: … -->`. It protects from duplicates: leave it there.
- Title and body belong to AuditMesh and are overwritten. Comments stay.
