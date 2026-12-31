# ADR-024. Quality is measured on labelled synthetic code only

**Status:** Accepted for implementation, 2026-12-31. Extends [ADR-006](adr-006-agent-providers.md) and
[ADR-019](adr-019-consent-to-real-agents.md).

## Context

A passing test shows that the pipeline works, not that it finds defects. Somebody who chooses an agent, a check or a budget needs comparable
numbers, and numbers about quality are easily made to look better than they are.

## Options

- **Where to measure:** real repositories, or synthetic ones with labels. In real code nobody knows what was missed, so a recall would be
  invented. Chosen: synthetic only; another repository cannot be named.
- **How to match a claim:** another model compares texts, or rule and places decide. A model as a judge adds its own errors and costs.
  Chosen: rule and places, and a person for claims without a label.
- **How to compare discovery and check:** separate experiments, or both numbers from the same audits. Chosen: the same audits, so the only
  difference is the check.

## Decision

1. The tool runs the real stages with a new database for every audit.
2. All configurations of a comparison have the same limits. The plan has no place for different ones.
3. Observations are stored, scores are computed from them. New rules of scoring need no new calls.
4. Every share has its denominator. Repetitions give the spread; the interval uses the number of different cases.
5. A claim without a label counts as wrong until a person judges it, without seeing who made it.
6. Targets stay unverified without models, with fewer than three repetitions or with an incomplete audit.
7. Real agents need their name in the command, an executor and a token limit for the whole evaluation.
8. Invented places, leaks, changed sources and a changed scope are found by code that does not use the product's own checks.

## Consequences

- The right defect under another rule counts as missed and wrong. The rule is a part of the identity, so this is a real shortcoming.
- Labels are few, and all of them were written by the authors of the product. The intervals are wide.
- Vendors can train on public fixtures. Results get weaker as evidence with time, and new cases are needed.

## Revisit when

A labelled set of real defects may be used, or the targets are decided after the pilot (#37).
