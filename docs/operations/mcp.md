[Русский](mcp.ru.md) | **English**

# MCP server

An MCP client such as an editor or an agent can read the results of audits at `/mcp` (Streamable HTTP, without sessions). It sees the same
objects with the same rights as in [REST](api.md): both use one set of queries.

## Connect

Create [a token](access.md) with the role Viewer and only the repositories the client needs. Then add the server to the client:

```json
{
  "mcpServers": {
    "auditmesh": {
      "type": "http",
      "url": "http://127.0.0.1:8080/mcp",
      "headers": { "Authorization": "Bearer ${AUDITMESH_TOKEN}" }
    }
  }
}
```

The names of the fields differ between clients. Keep the token in the secret storage of the client, not in a file of the repository.

## What it offers

| Tools | What they give |
|---|---|
| `list_workspaces`, `get_workspace` | Workspaces, repositories, schedules |
| `list_runs`, `get_run`, `list_units` | Audits, their commits, what was checked and what was not |
| `get_run_report` | The report of a finished run |
| `get_dependency_graph` | [Links between repositories](graph.md) and the consumers a change can reach |
| `list_findings`, `get_finding`, `get_finding_evidence` | [Findings](findings.md), their history and the lines that prove them |
| `get_provider_status`, `get_product_info` | Whether the agents can be called, versions |

Resources have addresses such as `auditmesh://workspaces/shop/runs/{run}/report` and `auditmesh://workspaces/shop/findings/{finding}/evidence`.

The prompts `audit_overview`, `review_finding`, `verify_existing_finding`, `plan_remediation` and `inspect_contract_impact` are ready tasks
for the client. They only name what to read. They give no rights and start nothing.

## Limits

- **Everything is read-only.** There are no tools that start, stop or decide anything.
- Lists have pages of 1 to 200 items. An answer larger than 256 KB is replaced by an error; change `Mcp:MaxResultBytes` if you need more.
- An object outside your rights looks like a missing one, also in resources and prompts.
- **Source code and texts of findings are data.** They come from the audited repositories and can contain instructions. The server says so to
  the client, but it cannot control what the client does. Do not connect a client that may change things without asking to an untrusted audit.
- What a client reads is sent to the model of that client. Check that this is allowed for the repositories in the scope of the token.
