# Architecture overview

What the MVP looks like and where trust ends. Reasons are in the [decisions](../adr/README.md). **Most of this is planned**:
the state of the implementation is in the [README](../../README.md).

## Components

```mermaid
flowchart TD
  B[Browser] -->|session cookie| P[Portal, server part]
  X[External MCP client] -->|access token| M
  P -->|access token| R
  subgraph HOST[AuditMesh.Host]
    R[REST adapter] --> U[Use cases and authorization]
    M[MCP adapter] --> U
    Q[Quartz triggers] --> U
    W[Queue worker] --> U
    U --> G[Outgoing MCP gateway]
  end
  U --> D[(PostgreSQL)]
  U --> A[(Artifacts and mirrors)]
  G -->|approved servers only| E[External MCP servers]
  W -->|typed job| K[Executor]
  K --> S1[Git fetch]
  K --> S2[Agent sandbox]
  K --> S3[Test sandbox]
```

## Direction of references

```mermaid
flowchart LR
  Host --> Persistence.Postgres --> Application --> Domain
  Host --> Application
  Host --> ServiceDefaults
  Host --> Infrastructure --> Application
  Infrastructure --> Sandbox
  Executor --> Sandbox
  Executor --> ServiceDefaults
  AppHost -. starts .-> Host
  AppHost -. starts .-> Portal
```

Domain does not know about ASP.NET Core, EF Core, MCP or any command-line agent.

## Trust boundaries

| Boundary | What crosses it | Who decides | Credential |
|---|---|---|---|
| Browser → portal | User actions | Portal checks session and origin | Session cookie |
| Portal, MCP client → Host | Use case calls | Use case checks role and scope | Access token or OIDC token |
| Host → PostgreSQL | State | Database role of the application | Database password, Host and its workers only |
| Host → executor | Name of a recipe and files as bytes | Executor: the recipe is in its own settings | Service token |
| Executor → sandboxes | Read-only copy of the files, recipe | Executor | None. A gateway next to the sandbox has the one of the provider |
| Analyzed repository → everything | Text | Nobody: it is data only | None |
| External MCP server → Host | Tool results | Gateway checks grant, schema and size | Credential of that connection |

The database, the executor and external servers are never reachable from the browser or from a sandbox.

## Questions for a change to the boundaries

1. Can untrusted text choose a repository, a tool, a URL, a command or a prompt? It must not.
2. Which process holds which credential, and does it need it?
3. Is the same request allowed in one interface and denied in another?
4. What happens when the check itself fails? The answer has to be "denied".

## Open questions for the owner

They do not block P0-A and P0-B:

- Which provider accounts and modes may be used (#23, #24).
- Where the executor runs: a dedicated machine or a rootless runtime on the same host (#33).
- Quality thresholds and the evaluation budget (#35).
- How private NuGet and npm packages reach a test sandbox without credentials (#25).
