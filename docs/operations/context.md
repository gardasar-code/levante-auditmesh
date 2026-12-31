[Русский](context.ru.md) | **English**

# External sources of context

An audit can ask external MCP servers about the contracts between repositories, for example a catalog of schemas. The answers help the
agent to understand a contract. **They never prove a finding**: that needs lines of the audited code.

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

## What leaves the installation

Only the values of `arguments`. The placeholders are `{contract}`, `{type}`, `{provider}` and `{consumer}`: names from the
[graph](graph.md). There is none for source code, paths or commits. The name of a contract comes from the audited code. The server gets
its own credential and never the one of a caller.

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
