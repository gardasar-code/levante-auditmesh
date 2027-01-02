[Русский](publishing.ru.md) | **English**

# SARIF and issues

> GitHub and GitLab were tested against stand-ins only. Nobody has written into a real project yet: begin with an empty private one.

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
    kind: gitHub                    # gitLab, or fake: keeps the issues in memory
    project: example/orders         # full name on the server
    credentialsRef: secret:tracker
    enabled: true                   # false by default: plans work, approvals do not
    repositories: [orders-api, orders-web]
    minSeverity: medium
    labels: [audit]
```

| Setting | |
|---|---|
| `apiUrl` | For a server of your own, for example `https://git.example.com/api/v3` (GitHub) or `https://git.example.com/api/v4` (GitLab) |
| `allowPublic` | `false` by default: nothing is written into a project that everybody can read |

The installation has to allow the server, and the token is a file:

1. `Integrations__AllowedHosts__0=api.github.com` (or `gitlab.com`, or your own). A server with a private address belongs into
   `Integrations__PrivateHosts__0`.
2. `secrets/integrations/tracker` with the token of an account made for this purpose. It needs access to this one project only:

| Server | Token |
|---|---|
| GitHub | Fine-grained token of a **user account**, *Issues: read and write*. Labels need write access to the repository. A token of an app does not work |
| GitLab | Project access token with the scope `api` and a role that may edit issues |

A finding goes to a target only if **all** its repositories are listed there.

Everything below is also in the portal under "Publications" and on the page of a finding.

1. **Plan.** `POST /publications` with `{"target": "tracker"}` shows every issue as it would be sent. Nothing leaves the installation. Name
   `findings` to choose them yourself. Reviewers can do it.
2. **Approve.** Read the texts, then `POST /publications/{id}/approve` with the `contentHash` of the plan. Only administrators can do it, within
   24 hours. Whoever can plan can also drop a waiting plan: `/refuse` with a `reason`. Nothing is sent, and the findings are free for another plan.
   A plan that would create an issue is refused when the finding got one in the meantime. A plan without issues is `empty` and waits for nobody.
3. **Look.** `GET /publications/{id}` shows every delivery, and the link of its issue once there is one.

| Delivery | Meaning |
|---|---|
| `pending` | Waits. With a reason: it was tried and will be tried again |
| `sent` | The issue is written, `/findings/{id}/issues` has the link |
| `superseded` | The finding changed after the approval. Make a new plan |
| `blocked` | A person has to correct a credential, a permission or the settings, then `/deliveries/{id}/retry` |
| `failed` | Six attempts without success, or the text was refused. `/retry` starts again |

| Reason | What to do |
|---|---|
| `does not accept the credential (401)` | The token is wrong or has expired |
| `has no right to do this (403)` | Give the account the right to write issues |
| `The project does not exist, or the credential cannot see it` | Check `project` and the access of the account |
| `Everybody can read this project` | Choose a private one, or set `allowPublic` |
| `did not take the labels` | The issue is written. The account may not set labels |
| `asks to wait` | Nothing. It goes on by itself |

- **One finding has one issue** in a target. The next plan updates it, or closes it when the finding needs no work. A new audit alone changes
  nothing.
- The last line of the body is a mark such as `<!-- auditmesh-finding: … -->`. It protects from duplicates: leave it there.
- Title and body belong to AuditMesh and are overwritten. Comments and labels of people stay.
- **The state of issues is read every six hours.** A closed issue does not close the finding: the page of the finding shows the difference. An issue
  that was removed can be planned again.
