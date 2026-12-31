# ADR-035. Further providers

**Status:** Accepted for implementation, 2026-12-31.

## Context

Codex and Claude Code send the source code to their vendors. Some repositories may not leave their network at all, and then no audit with a
model was possible. Every provider also differs in what it reports and refuses. So far an operator found that out during an audit.

## Options

- **A. Which provider comes next.** The program of another vendor, the API of one vendor, or the Chat Completions API that servers of many
  authors offer. Chosen: Chat Completions. vLLM, Ollama, LM Studio and llama.cpp run models in the own network, and one adapter serves all.
- **B. Who sends the question.** The Host, or a sandbox as for the programs. Chosen: the sandbox. The credential stays in the gateway, the
  limits of time and size are the same, and the Host does not need a way to the model.
- **C. What runs in the sandbox.** A further image, or the image of the executor with one more command. Chosen: the own image. It is there
  already and is updated together with the product.
- **D. A question longer than the model reads.** Trust the server, ask it for its length, or a limit in the settings. Chosen: the limit.
  Some servers cut the beginning of a long question and answer as if nothing had happened, and there is no common way to ask.
- **E. Differences between providers.** Text in the documentation, answers of a probe, or a closed list in the code. Chosen: the list. It is
  known before anybody enables a provider, and it can be shown and tested.

## Decision

1. The new provider is called `modelserver`. Its recipe has `Api=ChatCompletions` and the address of the server instead of an image and a
   command. The sandbox gets the same files as every agent and sends one question without tools.
2. The sandbox passes on the status and the answer. What they mean is decided in the adapter of the Host, and what it does not know counts as
   a failure, never as "nothing found".
3. `ProviderCatalog` names every provider, what is behind it and what it cannot do. The API, the MCP server and the portal show this
   list, also for providers that are switched off.
4. A provider that can cut a question needs `ContextTokens`. A longer question is not sent, and its files are reported as not checked. When
   the server counted far fewer tokens than the question has, its answer is refused as well.
5. A provider without a default model needs one in the settings of the workspace. The settings are refused otherwise.
6. Two failures are new. "Unsupported" (an unknown model, an unknown field) blocks the run until an operator repairs the settings. "Too
   long" makes a gap.
7. No provider replaces another one. This was the rule before, and it holds for the new failures too.
8. A further adapter passes the same tests: the answer, every failure, silence, a stop, and an audit that finds what the fake agent finds.

## Consequences

- A small model gives weak findings. The evaluation can compare it with others, but nobody has done it yet.
- The server may ignore the schema. Its answer is then refused, and the attempts are used up.
- `ContextTokens` has to match the settings of the server. A number that is too large is noticed only when much of the question is missing.
- The operator of the server sees the source code, and it is up to the installation who that is.
- AuditMesh does not start or update the server.

## Revisit when

- servers agree on a way to report their length;
- a provider needs a protocol that is not one question and one answer.
