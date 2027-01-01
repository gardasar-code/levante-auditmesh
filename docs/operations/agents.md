[Русский](agents.ru.md) | **English**

# Agents

A real agent is a command-line program of a model vendor, or the question to your own [model server](#model-server), in a sandbox of the
[executor](executor.md). It gets its instructions, the question and a schema of the answer. It has no tools, no repository and no way out except its provider.

**No real agent is enabled by default.** An audit uses one only after three steps: a recipe with a credential in the executor, the consent of
the installation, and a workspace that names the agent. Without any of them the run is blocked and nothing is sent. The provider `fake`
needs none of this: it calls no model.

| Agent | Version | Account |
|---|---|---|
| Codex CLI | 0.180.0 | API key of the OpenAI platform |
| Claude Code | 2.1.358 | API key of the Claude platform |
| OpenCode | 1.19.6 | Key of your model server, if it has one |
| Model server | yours | Its key, if it has one |

Subscriptions, ChatGPT and Claude, are not supported: their login would have to live inside the sandbox.

## What leaves the installation

Parts of the source code. With a real agent they go to the provider under your contract with it. Check that this is allowed for every
repository, and set a spending limit at the provider.

## Codex

1. Build the image. The version and the hashes of its content are fixed in `build/agents/codex`:

   ```bash
   docker build -t auditmesh-agent-codex build/agents/codex
   docker image inspect auditmesh-agent-codex --format '{{.Id}}'
   ```

2. Put the API key, one of its own for AuditMesh, into a file that only the executor can read.
3. Add the recipe to the settings of the executor. Its name has to be `codex`:

   ```bash
   Executor__Recipes__codex__Image=sha256:…
   Executor__Recipes__codex__Command__0=run-agent
   Executor__Recipes__codex__Environment__PROVIDER_KEY={token}
   Executor__Recipes__codex__Provider__Url=https://api.openai.com
   Executor__Recipes__codex__Provider__Paths__0=/v1/responses
   Executor__Recipes__codex__Provider__CredentialFile=/run/secrets/codex
   ```

The key stays in the gateway. The sandbox gets a key that is valid for one job.

## Claude Code

The same steps with the folder `build/agents/claude`. The recipe has to be called `claude`:

```bash
Executor__Recipes__claude__Image=sha256:…
Executor__Recipes__claude__Command__0=run-agent
Executor__Recipes__claude__Environment__PROVIDER_KEY={token}
Executor__Recipes__claude__Provider__Url=https://api.anthropic.com
Executor__Recipes__claude__Provider__Paths__0=/v1/messages
Executor__Recipes__claude__Provider__Header=X-Api-Key
Executor__Recipes__claude__Provider__Prefix=
Executor__Recipes__claude__Provider__CredentialFile=/run/secrets/claude
```

## Model server

A server with the Chat Completions API: vLLM, Ollama, LM Studio, llama.cpp, or a vendor that offers it. With a server in your own network the
source code does not leave it. No image is needed, the executor asks the question itself:

```bash
Executor__Recipes__modelserver__Api=ChatCompletions
Executor__Recipes__modelserver__Provider__Url=http://models.internal.example:8000
Executor__Recipes__modelserver__Provider__Paths__0=/v1/chat/completions
Executor__Recipes__modelserver__Provider__Private=true           # only for a server in your network
Executor__Recipes__modelserver__Provider__CredentialFile=/run/secrets/modelserver
```

A server without a key needs the file too, with any text in it. The Host gets, next to the settings of the next section:

```bash
Agents__Enabled__0=modelserver
Agents__Limits__modelserver__ContextTokens=65536
```

- **`ContextTokens` is required and has to match the server**: its limit for the question and the answer together, at least 24000. Some servers
  silently cut a longer question. Ollama does, and its default is often much smaller: set `OLLAMA_CONTEXT_LENGTH`. A
  question over the limit is not sent, and its files are reported as not checked.
- The code is cut into units that the model can read: about half of the room that 16000 tokens for the answer leave. With 65536 tokens a
  unit has at most 72 KiB, whatever `maxUnitBytes` says. A single larger file is reported as not checked.
- A workspace has to name the model: `provider: modelserver` and `model: <name on the server>`.
- `Executor__Recipes__modelserver__Environment__ANSWER_TOKENS` (16000) limits the answer. It is sent as `max_tokens`. When the server wants
  another name, set `…__ANSWER_TOKENS_FIELD=max_completion_tokens`. A longer answer is cut, refused and asked for again.
- The server should keep answers to a JSON schema (`response_format` with `json_schema`). An answer in another form is refused.
- Small models find little and are often wrong, see the [results with one of them](../development/evaluation.md#results). Measure yours before you rely on it, and
  let another model make the check.

## OpenCode

The program [OpenCode](https://github.com/anomalyco/opencode) in front of the same kinds of servers. Prefer it to `modelserver` for models that
think before they answer: `modelserver` asks for a strict schema, and many servers then cut the thinking off. OpenCode gets the schema as a
part of its instructions. The folder is `build/agents/opencode`, the recipe has to be called `opencode`:

```bash
Executor__Recipes__opencode__Image=sha256:…
Executor__Recipes__opencode__Command__0=run-agent
Executor__Recipes__opencode__Environment__PROVIDER_KEY={token}
Executor__Recipes__opencode__Provider__Url=http://models.internal.example:8000
Executor__Recipes__opencode__Provider__Paths__0=/v1/chat/completions
Executor__Recipes__opencode__Provider__Private=true              # only for a server in your network
Executor__Recipes__opencode__Provider__SingleCall=true           # required
Executor__Recipes__opencode__Provider__CredentialFile=/run/secrets/opencode
```

- The path is always `/v1/chat/completions`, the model and `Agents__Limits__opencode__ContextTokens` are set as for a
  [model server](#model-server).
- `SingleCall` lets a job ask the provider once. OpenCode repeats failed calls by itself, and no budget would know about them.
- `Executor__Recipes__opencode__Environment__ANSWER_TOKENS` (16000) limits the answer together with the thinking.
- **A server on the same machine.** The name `host.docker.internal` works with Docker Desktop. OrbStack gives it an address from `0.0.0.0/8`, and
  the gateway refuses such addresses. Put a small proxy into a container and name its address.

## Enable an agent

The settings of the Host. Both agents can be enabled:

```bash
Sandbox__Url=http://127.0.0.1:5390
Sandbox__TokenFile=/run/secrets/executor
Agents__Enabled__0=codex
```

This is the consent to send source code to that vendor. A workspace can only choose among the enabled agents, see
[Who does what](#who-does-what). `/api/v1/providers` shows for each agent whether it is enabled and whether the executor can run it now. That
question starts no program and calls no model.

Begin with one small repository that may be sent, and with low limits: every run costs money.

## Versions

Without further settings an agent stays at the version in its image. The executor can also install newer ones:

```bash
Executor__StateDirectory=/var/lib/auditmesh-executor
Executor__Recipes__codex__Updates__Program=codex       # or claude, opencode
Executor__Recipes__codex__Updates__Policy=OnStart
```

| Policy | What it does |
|---|---|
| `Pinned` | Installs exactly `Updates__Version` |
| `OnStart` | Installs the newest compatible version once after each start |
| `Scheduled` | The same every `Updates__Hours` (24) |
| `Manual` | Only when you ask |

- A package has to be signed by npm. Before it is used, the program has to pass a rehearsal with an invented provider: no call to a model, no
  credential. When something fails, the version that works stays.
- Compatible means: from the version in the table above, below the next main version (Codex: below 1.0, OpenCode: below 2.0).
- A run keeps the version it began with. A running job is never touched.
- `/api/v1/providers` shows the version and the last events. `/health/ready` of the executor says "Degraded" after a failed update.

```bash
A="Authorization: Bearer $(cat token)"
curl -H "$A" http://127.0.0.1:5390/v1/recipes/codex
curl -H "$A" --json '{"version":"0.181.0"}' http://127.0.0.1:5390/v1/recipes/codex/update
curl -H "$A" -X POST http://127.0.0.1:5390/v1/recipes/codex/rollback
```

An administrator can do the same in the [portal](portal.md#system). A rollback also moves runs that began with the bad version. That version returns only when you ask for it.

A mirror: `Executor__Registry__Url`, with `Executor__Registry__Private=true` in your own network. It has to pass on the signatures of npm,
or name its own key with `Executor__Registry__Keys__0__Id` and `__Key`.

## What a provider cannot do

`/api/v1/providers`, the MCP server and the [portal](portal.md#system) show this list, also for agents that are not enabled.

| | Codex | Claude Code | OpenCode | Model server |
|---|---|---|---|---|
| Has a default model | yes | yes | **no**, the workspace names one | **no**, the workspace names one |
| Says which model answered | **no** | yes | **no** | yes |
| Keeps to the schema of the answer | yes | yes | **depends on the model** | **depends on the server** |
| Reports tokens | yes | yes | **depends on the server** | **depends on the server**, otherwise the estimate counts |
| Says when a limit ends | yes | **no** | if the server sends `Retry-After` | if the server sends `Retry-After` |
| Tells a refusal from a missing answer | **no** | yes | **no** | yes |
| Refuses a question that is too long | yes | yes | **not always**, therefore `ContextTokens` | **not always**, therefore `ContextTokens` |
| Can be updated by AuditMesh | yes | yes | yes | **no** |

## Who does what

```yaml
provider: codex
model: model-a                                       # optional
agents:
  verification: { provider: claude }                 # another vendor makes the check more independent
  profiles:
    security: { provider: codex, model: model-b }
  alternatives:                                      # what `agent` in the request of a single run may name
    - { provider: claude, model: model-c }
```

A run keeps the choice it started with. AuditMesh never changes to another provider by itself: not after a failure and not when a quota is
used up.

## Limits

| Limit | Where | When it is reached |
|---|---|---|
| Calls and tokens of a run | `limits.maxCalls`, `limits.maxTokens`; `maxTokens` in a request can only lower it | The run ends as partial, the next one begins with what is left |
| Parallel calls of a provider | `Agents__Limits__codex__MaxConcurrent` (2) | Tasks wait for a place |
| Calls and tokens of a provider per day | `Agents__Limits__codex__MaxCallsPerDay` (1000), `…__MaxTokensPerDay` (10000000) | Tasks wait until midnight UTC |
| Length of one question with its answer | `Agents__Limits__modelserver__ContextTokens`, optional for the others | It is not sent, its files are reported as not checked |

- Every call is reserved with an upper estimate before it is made. The reported usage replaces the estimate. A call without a report keeps
  it, because it may have been paid for.
- The analysis takes at most 70 % of the budget of a run. The rest is for the checks.
- The usage shows what providers **reported**. "Unknown" is not zero, and the estimate has its own column. There are no prices.
- These limits do not replace a spending limit at the provider.

## What a failure means

| Failure | What the queue does |
|---|---|
| The agent is not enabled | The run is blocked |
| The executor has no recipe, credential or isolation for the agent | The run is blocked. Nothing runs outside a sandbox |
| The executor is starting or has stopped | All calls wait from 15 seconds up to 10 minutes and go on by themselves |
| All places of the executor are taken | The task waits 15 seconds |
| The account is not accepted | The run is blocked, and no run calls the provider. Repair the account and resume a run |
| The quota is used up | All calls of the provider wait for the moment it named, otherwise for an hour |
| Too many calls | All calls wait as the provider asked, otherwise from one minute up to half an hour |
| Five outages in a row | All calls wait from five minutes up to an hour, then one call tries |
| The provider does not know the model or a part of the request | The run is blocked. Correct the settings and start a new one |
| The model declined, or the question is too long for it | The unit is recorded as not checked |
| No answer, a broken answer, an outage | A limited number of repeated attempts |

A task that waits loses no attempt. After a crash of the Host, the executor or the provider a run goes on where it stopped: finished answers are
kept, an interrupted question is asked again and can be paid for twice.

The programs do not repeat a call after a failure of the provider. Claude Code asks the model once more when an answer does not follow the
schema or was stopped by a filter. `/api/v1/providers` and the MCP server show why a provider is held back and until when. Messages of the programs are not stored: they only choose a row of this table.
