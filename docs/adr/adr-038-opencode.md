# ADR-038. OpenCode in front of own models

**Status:** Accepted for implementation, 2027-01-01.

## Context

The provider `modelserver` asks a server with the Chat Completions API directly and requires an answer in the form of a strict schema. A trial
with three local models in LM Studio showed the limit of this way: a strict schema applies to the first token, so a model that thinks before
it answers cannot think. Two of the three gave an empty or a wrong answer to "6 × 7". Without the schema all of them were right.

OpenCode is an open program that talks to servers of many vendors and handles the thinking of their models.

## Options

- **A. Change `modelserver`.** Send no schema, or a setting for it. Rejected for now: the schema is right for servers that
  apply it only to the answer, and a run must not depend on a setting nobody can check.
- **B. The program in the sandbox like Codex and Claude Code.** Chosen: the same isolation, the same versions with a rehearsal.
- **C. The schema.** As `response_format`, or as a part of the instructions. Chosen: the instructions. The Host checks every answer anyway.
- **D. Calls the program repeats by itself.** After 429 it asked again and again for half a minute, and there is no setting for it. Trust the texts of errors,
  change the program, or stop it in the gateway. Chosen: the gateway.

## Decision

1. The new provider is called `opencode`. It has no tools, no second call for a title or a summary, no plugins and no updates of its own.
2. `Provider:SingleCall=true` lets a job ask once. A further call is refused without asking the provider. The executor does not start with a
   recipe for OpenCode without it.
3. With `SingleCall` a failure reaches the program with the status 424 and an encoded text. The program repeats neither the status nor the words
   it knows, and the adapter of the Host reads the real status from its output.
4. One fence of Markdown around the whole answer is taken off. Any other text around it makes the answer wrong.
5. Everything ADR-035 says about a model server is true here too: a model has to be named, and `ContextTokens` is required.

## Consequences

- One question costs one call, whatever a later version of the program does.
- The program adds its own lines to the instructions: the name of the model, the system and the date.
- The name of the model in the answer is not reported.
- An answer that does not follow the schema costs an attempt.
- The image has about 320 MB.

## Revisit when

- OpenCode 2 is released: its settings have another form, and versions from 2.0 are not installed;
- the program can take a schema without stopping the thinking.
