[Русский](agents.ru.md) | **English**

# Agents

A real agent is a command-line program of a model vendor in a sandbox of the [executor](executor.md). It gets its instructions, the
question and a schema of the answer. It has no tools, no repository and no way out except its provider.

**An audit cannot choose a real agent yet**: that comes with #28. The adapters can be prepared and tested today.

| Agent | Version | Account |
|---|---|---|
| Codex CLI | 0.180.0 | API key of the OpenAI platform |
| Claude Code | 2.1.358 | API key of the Claude platform |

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

- Every call is reserved with an upper estimate before it is made. The reported usage replaces the estimate. A call without a report keeps
  it, because it may have been paid for.
- The analysis takes at most 70 % of the budget of a run. The rest is for the checks.
- The usage shows what providers **reported**. "Unknown" is not zero, and the estimate has its own column. There are no prices.
- These limits do not replace a spending limit at the provider.

## What a failure means

| Failure | What the queue does |
|---|---|
| The executor refuses to run the agent | The run is blocked. Nothing runs outside a sandbox |
| The account is not accepted | The run is blocked, and no run calls the provider. Repair the account and resume a run |
| The quota is used up | All calls of the provider wait for the moment it named, otherwise for an hour |
| Too many calls | All calls wait as the provider asked, otherwise from one minute up to half an hour |
| Five outages in a row | All calls wait from five minutes up to an hour, then one call tries |
| The model declined | The unit is recorded as not checked |
| No answer, a broken answer, an outage | A limited number of repeated attempts |

The programs do not repeat a call after a failure of the provider. Claude Code asks the model once more when an answer does not follow the
schema or was stopped by a filter. `/api/v1/providers` and the MCP server show why a provider is held back and until when. Messages of the programs are not stored: they only choose a row of this table.
