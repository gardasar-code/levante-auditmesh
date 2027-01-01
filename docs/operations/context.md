[Русский](context.ru.md) | **English**

# External sources of context

An audit can ask external MCP servers about contracts, decisions of the team and code. The answers help the
agent to understand what the code is meant to do. **They never prove a finding**: that needs lines of the audited code.

Nothing is asked by default. Two people have to agree: the installation allows the address, and the workspace approves each tool.

## Allow the address

| Variable | Meaning |
|---|---|
| `Context__AllowedHosts__0` | A public server, with a port when it is not 443. Only https |
| `Context__PrivateHosts__0` | A server of your own network. It can have a private address and use http |
| `Context__SecretsDirectory` | One file with a token per credential, named like it |

Link-local addresses, among them the metadata services of clouds, are always refused. Redirects are refused too.

## Approve the tools

1. Describe the server in the settings, without `enabled`:

   ```yaml
   workspaces:
     - id: shop
       contextServers:
         - id: schema-catalog
           url: https://schemas.example.com/mcp
           credentialsRef: secret:schema-catalog
   ```

2. Look at what it offers:

   ```bash
   dotnet Levante.AuditMesh.Host.dll discover auditmesh.yaml shop schema-catalog
   ```

3. Read the descriptions, copy the digests of what you approve, and enable the server:

   ```yaml
           enabled: true
           capabilities:
             - tool: get_schema
               digest: 5f0c…            # 64 digits
               arguments: { contract: "{contract}" }
             - resource: schemas://contracts/{name}/notes
               digest: 91ab…
               arguments: { name: "{provider}" }
   ```

The digest covers the name, texts, schemas and hints. **When the server changes any of them, the approval ends** until you look again.
A tool that does not call itself read-only cannot be used.

| Key | Default | Largest |
|---|---|---|
| `maxCallsPerRun` | 20 | 200 |
| `maxResultBytes` | 131072 | 524288 |
| `timeoutSeconds` | 30 | 120 |

## Kinds of sources

| `kind` | Placeholders in `arguments` | Asked |
|---|---|---|
| `schemas` (default) | `{contract}`, `{type}`, `{provider}`, `{consumer}` | For every link of the [graph](graph.md) |
| `documentation` | The same, or `{repository}` and `{profile}` | For links, or once per repository and profile |
| `code` | `{repository}`, `{profile}`, `{commit}`, `{directory}` | Once per directory with files to check |

The last two need a complete approval:

```yaml
        - id: decisions
          kind: documentation
          url: https://docs.example.com/mcp
          credentialsRef: secret:decisions
          version: 2.1.0                # as `discover` shows it
          license: CC-BY-4.0            # what you have read, only a record
          approvedUntil: 2027-06-30     # the last day, in UTC
          repositories: [orders-api]    # nothing is asked about others
          enabled: true
          capabilities:
            - { tool: find_decisions, digest: 77c1…, arguments: { repository: "{repository}" } }
```

**Go through the [list of the review](../security/context-sources.md#before-you-approve-a-server) first.** AuditMesh comes with no list of servers and
installs none. For `schemas` the four settings are optional.

When the version is another one or the last day is over, nothing is asked and the run is partial. Look at the server again and change the
settings.

## What leaves the installation

Only the values of `arguments`. There is no placeholder for source code. Commits and directories are possible for `code` only. The name of a
contract comes from the audited code. The server gets its own credential and never the one of a caller, and two addresses cannot share one, not even in different workspaces.

## What a run does with the answers

- The questions are asked once, before the analysis. An agent cannot ask anything itself.
- Values that look like credentials are removed. The answer is stored with its hash like other evidence, for 180 days.
- `/runs/{id}/context` and the report show the server, the version, the arguments, the time and the result of every question.
- An approval has to hold when the question is asked. If you disable the server or a capability after a run was created, it is not asked.
- **A question without an answer makes the run partial.** The audit goes on, and the agent is told what is missing.
- After a failure of the connection the server is not asked again in the same run.
- An administrator can stop a server in the [portal](portal.md#system) without a change of the file. It works at once and also for running
  audits. It cannot allow more than the file does.

A new answer alone does not repeat the analysis of unchanged code in an incremental run. Start a full run for it.
