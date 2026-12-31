[Русский](webhooks.ru.md) | **English**

# Webhooks and messages

GitHub or GitLab reports a new commit, and AuditMesh checks it at once. The result can be announced in another system. Both are off by default.

> Tested with synthetic events and a local git server. Nobody has connected a real GitHub or GitLab yet.

## Audits from a git server

```yaml
webhooks:
  - id: orders-api
    kind: gitHub                 # or gitLab
    enabled: true
    secretRef: secret:orders-hook
    project: example/orders-api  # full name on the server
    repository: orders-api       # id in these settings
    events: [push, proposal]     # both by default
    maxRunsPerDay: 20            # for this webhook
    maxTokens: 200000            # optional, less than the workspace allows
```

1. Put a long random key into `secrets/integrations/orders-hook`. Outside Compose name the directory in `Integrations__SecretsDirectory`.
2. Open **only the path `/hooks/`** of the API to the git server, with TLS ([Open it to others](deployment.md#open-it-to-others)), and add the
   public name to `AUDITMESH_API_HOSTS`.
3. Create the webhook on the server. Its address is `https://<your host>/hooks/<workspace>/<webhook id>`.

| Server | Settings of the webhook |
|---|---|
| GitHub | Content type `application/json`, the key as *Secret*, events *Pushes* and *Pull requests* |
| GitLab | A *signing token*: it starts with `whsec_`, copy it into the file. Events *Push* and *Merge request*. The older *Secret token* works too, but does not sign the content |

An event only says that a commit exists. Repository, profiles, agent and limits come from the settings.

| Answer | Meaning |
|---|---|
| `202` `started` | The audit is in the queue |
| `200` `repeated` | This commit is already known |
| `200` `ignored` | Another branch, a draft, a copy of the project or an event that needs no audit |
| `200` `limited` | `maxRunsPerDay` is reached |
| `400` | Not JSON, or an event of another project |
| `401` | Unknown address, switched off, no key or a wrong signature. The log of the Host has the reason |
| `413`, `429` | More than 2 MB; more than 120 events a minute from one address |

### Proposed changes

A pull or merge request is checked before the merge, in the files it changes. The report lists what is new, known, back or gone.

- **The findings of the workspace do not change.** They follow after the merge, with the next audit of the branch.
- Tests are never run for it, and contracts with other repositories are not checked.
- Drafts are ignored. So are copies of the project (forks): with `forks: true` a stranger can spend your budget.
- A new commit stops the audit of the older one.

## Messages

```yaml
notifications:
  - id: team
    enabled: true
    url: https://hooks.example.com/auditmesh
    secretRef: secret:team-signature       # optional: signs the messages
    events: [auditFinished, auditStuck]
    repositories: [orders-api]             # optional, by default the whole workspace
```

| Event | When |
|---|---|
| `auditFinished` | An audit ended, completely or with gaps |
| `auditStuck` | An audit failed or waits for an operator |
| `approvalWaiting` | A client of MCP waits for the decision of a person. Only without `repositories` |
| `deliveryStuck` | An approved issue could not be written. Only without `repositories` |

The installation has to allow the receiver:

| Setting | Meaning |
|---|---|
| `Integrations__AllowedHosts__0` | A public host, for example `hooks.example.com`. Only https |
| `Integrations__PrivateHosts__0` | A host inside your network, for example `chat.internal:8080` |
| `Mcp__PortalUrl` | Address of the portal. Without it messages have no links |

An address that is itself a secret belongs into a file: `urlRef: secret:<name>` instead of `url`.

```json
{
  "schemaVersion": 1,
  "type": "audit.finished",
  "text": "Audit of orders-api finished: 2 new, 0 came back, 1 resolved. High or critical among the new ones: 1. https://…",
  "data": { "workspace": "shop", "runId": "…", "status": "succeeded", "findings": { "new": 2 } }
}
```

- A message has numbers, states and ids. **Titles, paths and code are only behind the link**, for readers with access.
- The field `text` is what simple chats show. Others need a small converter in between.
- Signed messages follow [Standard Webhooks](https://www.standardwebhooks.com). `webhook-id` is the same in every attempt: use it to drop repetitions.
- After an error there are up to six attempts in about an hour. `401`, `403`, `404` and a host that is not allowed end it at once.
- `GET /api/v1/workspaces/{id}/notifications` shows what was sent and why something was not. The alert `delivery_failed` reports it too.
- A new target gets nothing about the past, and after a long stop only the last three days.
