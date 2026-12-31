# ADR-016. A regression test supports a finding and never decides

Status: accepted, [#25](https://github.com/gardasar-code/levante-auditmesh/issues/25). 31 December 2026. Implements the third workload of
[ADR-007](adr-007-execution-sandbox.md), extends [ADR-011](adr-011-evidence-identity-retention.md).

## Context

A failing test is strong evidence for a person. But the test is written by a model, it runs inside the analyzed code, and a build that
fails for another reason looks similar to a defect.

## Alternatives

- **Run the tests of the repository.** Shows whether they pass, not whether the defect exists.
- **Let a reproduced test confirm and a passing one refute.** The code under test can write its own report. A test that misses the trigger
  would close real defects.
- **A new test with a control, as additional evidence.** Chosen.

## Decision

1. Only a defect that the source check confirmed gets a test, and only when the settings of the repository name a recipe.
2. The agent returns the text of one file with two named tests. The control uses the same code without the trigger. "Reproduced" needs a
   passed control and a failed test of the defect, each exactly once in a JUnit report. Everything else is "not reproduced" or
   "inconclusive".
3. The operator owns the image, the command and the directory of the test. The agent chooses a file name that is not taken.
4. The recipe has no provider, so the sandbox has no network and no key. The Host refuses other recipes.
5. Dependencies are a part of the image. Nothing is restored in a job.
6. The result is stored next to the check with a file as evidence: the test, two results with short redacted messages, the digest of the
   image. The verdict, the severity and the state of a finding do not change.
7. Writing and running are two tasks of the stage Verify. A repeated run does not ask the agent again.

## Consequences

- One more agent call for every confirmed defect of such a repository.
- A missing executor or an old image never makes an audit worse than one without tests.
- An inconclusive source check is not saved by a test, although that would be possible.

## Revisit when

The pilot shows how often tests reproduce real defects, or tests of two repositories together are needed.
