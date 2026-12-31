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

## What a failure means

| Failure | What the queue does |
|---|---|
| The executor refuses to run the agent | The run is blocked. Nothing runs outside a sandbox |
| The account is not accepted | The run is blocked |
| The quota is used up | The task waits for the moment the provider named, otherwise for an hour |
| Too many calls | The task waits as the provider asked |
| The model declined | The unit is recorded as not checked |
| No answer, a broken answer, an outage | A limited number of repeated attempts |

The programs do not repeat a call after a failure of the provider. Claude Code asks the model once more when an answer does not follow the
schema or was stopped by a filter. Messages of the programs are not stored: they only choose a row of this table.
