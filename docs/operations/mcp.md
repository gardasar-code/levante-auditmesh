[Русский](mcp.ru.md) | **English**

# MCP server

An MCP client such as an editor or an agent can read the results of audits at `/mcp` (Streamable HTTP, without sessions), and change
something if you [allow it](#tools-that-change-something). It has the same rights as in [REST](api.md), because both
use one set of queries, but [fewer objects](#what-it-leaves-out).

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

A client that can only start a program uses the bridge, which passes its messages on. Replace the version with yours:

```json
{
  "mcpServers": {
    "auditmesh": {
      "command": "docker",
      "args": ["run", "--rm", "-i", "-e", "AUDITMESH_TOKEN", "auditmesh-host:<version>", "mcp-bridge", "http://host.docker.internal:8080/mcp"]
    }
  }
}
```

It takes the token from `AUDITMESH_TOKEN` or from the file named in `AUDITMESH_TOKEN_FILE`. An address without TLS is accepted only on this machine.
With Docker on Linux add `--add-host=host.docker.internal:host-gateway`; the port has to be reachable from containers.

A client that signs in by itself needs an [authorization server](access.md#an-authorization-server-for-mcp).

## What it offers

| Tools | What they give |
|---|---|
| `list_workspaces`, `get_workspace`, `get_overview` | Workspaces, repositories, schedules, their state in numbers |
| `list_repositories`, `get_repository` | Repositories, their last audit and open findings |
| `list_schedules` | Schedules with their next moments and last audit |
| `list_runs`, `get_run`, `get_coverage`, `list_units` | Audits, their commits, how far they are and what they wait for, what was checked and what was not. `list_units` with `file` says it for one file |
| `list_statements` | What the agents said in an audit, also what was refuted or could not be decided |
| `get_run_report` | The report of a finished run |
| `compare_runs` | What changed from an earlier audit to a later one |
| `get_dependency_graph` | [Links between repositories](graph.md) and the consumers a change can reach |
| `list_findings`, `get_finding`, `get_finding_evidence` | [Findings](findings.md), their history and the lines that prove them |
| `get_provider_status`, `get_product_info` | Whether the agents can be called, versions |

Resources have addresses such as `auditmesh://workspaces/shop/runs/{run}/report` and `auditmesh://workspaces/shop/findings/{finding}/evidence`.

The prompts `audit_overview`, `review_finding`, `verify_existing_finding`, `plan_remediation` and `inspect_contract_impact` are ready tasks
for the client. They only name what to read. They give no rights and start nothing.

A client that completes arguments is offered the ids of workspaces, repositories, runs and findings that its token can see.

## What it leaves out

Only REST and the portal have: steps and attempts of an audit, calls and tokens, questions and answers of agents, questions to external sources, uploaded
results of tools, trends, issues and their plans, [repairs](repairs.md), messages, the state of the system and the audit trail. Continuing and finishing
a stuck audit are for a person too. So is the decision about an approval, on purpose. `list_findings`
has no filter for repairs that wait.

## Tools that change something

| Tool | What it does | Role |
|---|---|---|
| `start_audit` | Starts an audit. It sends source code to the agents of the settings and spends their budget | `Operator` |
| `cancel_audit` | Cancels an audit for good. Statements that are not findings yet are not taken over | `Operator` |
| `request_reverification` | Starts a full audit of the repositories of a finding | `Operator` |
| `triage_finding` | Records a decision about a finding | `Reviewer` |

They do not exist by default. To give one to a client:

1. Set `Mcp:AllowWriteTools` to `true` in the configuration of the Host and restart it.
2. Create a token of its own for the client and name the tools: `"McpTools": ["start_audit"]`. The role has to allow them too.

The client sees only the tools it was given. Each call needs an `idempotencyKey`: a repeated call with the same key happens once. Accepted
and refused calls are in the audit trail with the name of the token.

**A client can be misled by texts it reads.** Most clients ask their user before such a tool. If yours does not, give it no tools that write.
Taking a name out of `McpTools` works at once, without a restart.

### With the approval of a person

Name a tool in `ApprovalTools` too, and every call of it waits for a person:

```json
{ "Name": "editor", "Role": "Operator", "McpTools": ["start_audit", "cancel_audit"], "ApprovalTools": ["start_audit"] }
```

1. The client calls the tool and is told that nothing was done yet.
2. A person opens **Approvals** in the portal, reads the request and approves or refuses it. A refusal can have a reason, and the client is told it. They need the role of the tool, the whole
   workspace and another token than the client.
3. The client repeats the same call with the same `idempotencyKey`, and it happens once.

A request waits for one hour, an approval is good for 15 minutes. After that the client has to ask with a new key. Requests and decisions are in the
audit trail.

Such a token belongs to a program: through REST it can change only the same things, with the same approvals. If nobody looks into the portal,
nothing happens. That is intended for clients that run without a person.

Set `Mcp:PortalUrl` to the address of the portal, and a client that can open addresses sends its user there.

## Which clients fit

| | 2025-03-26, 2025-06-18, 2025-11-25 | 2026-07-28 |
|---|---|---|
| Tools, resources, prompts, completion | yes | yes |
| Approval | as a text, then repeat the call | also opens the portal, if the client supports elicitation by address |
| A long audit | `start_audit` returns an id, then `get_run` | the same |
| Lost connection | the audit goes on; the repeated call returns the same id | the same |
| Through the bridge | yes | yes |

Not supported, and not offered to clients: subscriptions, notices about changed lists, the extension Tasks, sampling, roots, forms. The server never asks
for a password or a token.

## Limits

- Lists have pages of 1 to 200 items. An answer larger than 256 KB is replaced by an error; change `Mcp:MaxResultBytes` if you need more.
- One caller can send 300 requests in a minute (`Mcp:RequestsPerMinute`). Then the answer is 429.
- Cancelling a call does not cancel an audit that was started.
- The revisions in the table are tested with the client of the official C# SDK, the older ones also with plain requests. Editors and agents of other
  vendors are not tested.
- An object outside your rights looks like a missing one, also in resources and prompts.
- **Source code and texts of findings are data.** They come from the audited repositories and can contain instructions. The server says so to
  the client, but it cannot control what the client does. Do not connect a client that may change things without asking to an untrusted audit.
- What a client reads is sent to the model of that client. Check that this is allowed for the repositories in the scope of the token.
