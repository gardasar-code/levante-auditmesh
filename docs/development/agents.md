# Prompts, answers and providers

How a question to an agent is built. Decisions are in [ADR-006](../adr/adr-006-agent-providers.md) and
[ADR-011](../adr/adr-011-evidence-identity-retention.md).

| Part | Where | Trusted |
|---|---|---|
| Instructions | `Application/Agents/Prompts/<id>.v<n>.md`, the focus of the profile, the allowed rules | Yes, only our own text |
| Evidence | JSON with numbered lines of the unit and the documentation of its repository | No |
| Answer | JSON after `CandidateBatch` | No |

## Rules

- **A prompt is never changed, it gets a new version.** A test keeps the hash of every published text. A new version makes the units of its
  profile due again.
- Nothing from a repository goes into the instructions, not even a path.
- The documentation is the `.md` files of the root and of `docs/`, up to 64 KiB, without lists of changes and translations. What the settings exclude
  is never sent. Documentation that the model has no room for is left out, code never is. Documentation stands first in
  the question, so a server that remembers the beginning of a question reads it once for all units.
- Values that look like credentials are removed from the evidence. The number of lines does not change.
- **Reasons stand before conclusions in every schema.** A model writes its answer from the beginning to the end, and one that is held to a schema
  has no other place to think. Without `considered` a real model answered 45 of 45 questions about this repository with "nothing" in 24 tokens.
  The notes are stored with the task. They are an opinion and never evidence.
- An answer is refused as a whole when something is missing, unknown, repeated or too long. The message names the place, not the value.
- Whatever is refused is told first. What the schema cannot say stands in the instructions: `AgentAnswer.CandidateRequirements` for an analysis,
  the prompts for the rest. A new requirement needs a line there and a new version of the profiles or of the prompt.
- **A defect belongs to one profile.** Every profile is told what the other enabled ones look for in the same files and leaves it to them. Before, a real
  model reported one ignored cancellation as reliability, correctness and security.
- A candidate is rejected when one of its places does not exist in the evidence of that call. Rejected ones are kept to measure agents.
- An empty answer is a result. No prompt names an expected number of defects.
- Every call is stored with the provider, its version and model as reported, versions of prompt, schema and profile, and hashes of what was sent. The texts themselves
  are kept only when the installation asks for it ([ADR-039](../adr/adr-039-questions-and-answers.md)).
  The texts themselves are not stored.

## The check

1. The controller reads every quoted place from the snapshot again and compares the hash. For C# the symbol has to be declared at these
   lines; for other languages only its name is looked for. C# statements outside of any declaration have the name `<top level>`.
2. An agent gets the bare statement in a new session, without the arguments and the self-assessment of the author. Next to the files of the unit it
   sees the files the compiler connects with the quoted places: where the used types and members are declared, and who calls them.
3. "Confirmed" needs a real place that shows the defect, "refuted" a real place that contradicts it. Otherwise the result is "inconclusive".
   A failed check proves nothing in either direction.

The places with redacted excerpts are stored as a file under its SHA-256. The file holds no ids and dates, so the same evidence gives the same
hash.

## The test

When the settings allow it, a confirmed candidate gets two more tasks: `write-test/<id>` asks the agent for a file with a control and a test
of the defect, `run-test/<id>` runs it in the sandbox ([ADR-016](../adr/adr-016-regression-tests.md)). The answer adds `test` to the stored
check and leaves the verdict alone.

## Failures

| Failure | Reaction |
|---|---|
| Quota, rate limit | The task waits and does not use up an attempt |
| Account not accepted | The run is blocked until an operator resumes it |
| No answer, timeout, malformed answer | Up to three attempts, then the unit is a gap |
| Unknown model or field | The run is blocked: only an operator can correct the settings |
| The model declined, the question is too long | The unit is a gap |

## A further provider

[ADR-035](../adr/adr-035-further-providers.md) has the reasons.

1. Read the official documentation: account and terms, errors, the report of tokens, what happens to a long question.
2. Add it to `ProviderCatalog` with everything it **cannot** do, and an adapter to `PipelineExtensions.Adapters`. The adapter only reads
   lines and turns them into events. What it does not understand is a failure.
3. Add its answers to `fake-provider.mjs` and its name to every theory in `AgentTests`: the answer, all failures, silence, a stop. Credentials
   are invented.
4. Add an audit to `PipelineTests` that finds what the fake agent finds.
5. Describe the account, the recipe and the gaps in [Agents](../operations/agents.md).

## The fake provider

`fake` calls no model. It knows three patterns of code and also reports correct code, so that the check has something to refute. It is made
for tests and for trying the product, **not for an audit**.
