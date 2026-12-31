[Русский](mcp.ru.md) | **English**

# MCP server

An MCP client such as an editor or an agent can read the results of audits at `/mcp` (Streamable HTTP, without sessions), and change
something if you [allow it](#tools-that-change-something). It sees the same objects with the same rights as in [REST](api.md): both use one set of queries.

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

A client that signs in by itself needs an [authorization server](access.md#an-authorization-server-for-mcp).

## What it offers

| Tools | What they give |
|---|---|
| `list_workspaces`, `get_workspace`, `get_overview` | Workspaces, repositories, schedules, their state in numbers |
| `list_repositories`, `get_repository` | Repositories, their last audit and open findings |
| `list_schedules` | Schedules with their next moments and last audit |
| `list_runs`, `get_run`, `get_coverage`, `list_units` | Audits, their commits, what was checked and what was not |
| `get_run_report` | The report of a finished run |
| `get_dependency_graph` | [Links between repositories](graph.md) and the consumers a change can reach |
| `list_findings`, `get_finding`, `get_finding_evidence` | [Findings](findings.md), their history and the lines that prove them |
| `get_provider_status`, `get_product_info` | Whether the agents can be called, versions |

Resources have addresses such as `auditmesh://workspaces/shop/runs/{run}/report` and `auditmesh://workspaces/shop/findings/{finding}/evidence`.

The prompts `audit_overview`, `review_finding`, `verify_existing_finding`, `plan_remediation` and `inspect_contract_impact` are ready tasks
for the client. They only name what to read. They give no rights and start nothing.

## Tools that change something

| Tool | What it does | Role |
|---|---|---|
| `start_audit` | Starts an audit. It sends source code to the agents of the settings and spends their budget | `Operator` |
| `cancel_audit` | Cancels an audit for good | `Operator` |
| `request_reverification` | Starts a full audit of the repositories of a finding | `Operator` |
| `triage_finding` | Records a decision about a finding | `Reviewer` |

They do not exist by default. To give one to a client:

1. Set `Mcp:AllowWriteTools` to `true` in the configuration of the Host and restart it.
2. Create a token of its own for the client and name the tools: `"McpTools": ["start_audit"]`. The role has to allow them too.

The client sees only the tools it was given. Each call needs an `idempotencyKey`: a repeated call with the same key happens once. Accepted
and refused calls are in the audit trail with the name of the token.

**A client can be misled by texts it reads.** Most clients ask their user before such a tool. If yours does not, give it no tools that write.
Taking a name out of `McpTools` works at once, without a restart.

## Limits

- Lists have pages of 1 to 200 items. An answer larger than 256 KB is replaced by an error; change `Mcp:MaxResultBytes` if you need more.
- One caller can send 300 requests in a minute (`Mcp:RequestsPerMinute`). Then the answer is 429.
- Cancelling a call does not cancel an audit that was started.
- Tested protocol revisions: 2025-03-26, 2025-06-18 and 2025-11-25, with the client of the official C# SDK and with plain requests.
- An object outside your rights looks like a missing one, also in resources and prompts.
- **Source code and texts of findings are data.** They come from the audited repositories and can contain instructions. The server says so to
  the client, but it cannot control what the client does. Do not connect a client that may change things without asking to an untrusted audit.
- What a client reads is sent to the model of that client. Check that this is allowed for the repositories in the scope of the token.
