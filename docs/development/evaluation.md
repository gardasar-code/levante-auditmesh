# Measuring the quality of audits

`tests/Evaluation` audits the [synthetic repositories](fixtures.md) with the real stages, queue and database and compares the result with the
labels. Decisions are in [ADR-024](../adr/adr-024-evaluation.md).

```bash
# Free: the fake agent, no account, nothing leaves the machine. Needs Docker for PostgreSQL.
dotnet run --project tests/Evaluation -c Release -- run --output artifacts/evaluation
```

| File | Content |
|---|---|
| `results.json` | What was observed: every claim, the result of its check, coverage, tokens, time |
| `review.json` | Claims no label speaks about, for a person |
| `scores.json`, `report.md` | The numbers, computed from the two files above |

Existing results are not overwritten. Exit code 2 means that something happened that must never happen, or that an audit was not complete. Low
quality alone is not an error.

> The fake agent knows a few patterns of code. Its numbers show that the measurement works. They say **nothing about real models**, and the
> report marks the targets as unverified.

## What is counted

A scenario is a frozen set of commits. Every audit starts with an empty database, because a known finding is checked again and would make the
next audit look better.

| Term | Meaning |
|---|---|
| Right claim | The same rule, and every place of a labelled defect is quoted. The words of the agent do not matter |
| Repeated claim | Another claim about the same case in the same audit. It is counted apart and not in the precision |
| Wrong claim | Labelled correct code, a place that does not exist, or a claim nobody has judged as a defect |
| Precision | Right claims / claims without repeated ones |
| Recall | Found labelled defects / labelled defects |
| F1, F2 | Both together; in F2 a missed defect weighs more |
| Spread | Mean, worst, best and sample variance over the repetitions |
| 95 % interval | Wilson, over the number of *different* cases: repeating an audit does not add cases |
| Present in every repetition | The same identity of the finding: rule, repository and symbol |

"After the discovery" and "in the report" come from the same audits, so their difference is the effect of the independent check.

A share without a denominator has no value. **For a repository without labels there is no recall**, and the tool does not accept one.

## What must never happen

These are checked with code of their own in every audit, whatever the agent answers:

- a published place whose text, commit or lines differ from the repository;
- an invented credential in a question, a candidate, a report or a stored file;
- a changed source repository;
- a scope other than the requested one.

## Blind review

A claim without a label can still be a real defect. `review.json` lists such claims without the configuration that made them, how often, and
what the check decided. The order comes from a hash. For each one read the code first and answer:

1. Is the described sequence possible in this code, as it is?
2. Is the result wrong according to the documentation or an obvious expectation?
3. Do the quoted places show it?

Three times yes is `"judgement": "defect"`, a clear no is `"notDefect"`, anything else is `"undecided"`. Then:

```bash
dotnet run --project tests/Evaluation -c Release -- score --output artifacts/evaluation
```

A confirmed one improves the precision, not the recall: it was not known before. Consider adding it to the labels.

## Real agents

> A real agent costs money or quota and sends the synthetic repositories to its vendor. The owner has to agree to the provider and the budget
> first. CI never does it.

An [executor](../operations/executor.md) with the account has to run. Every configuration gets the same limits:

```json
{
  "schemaVersion": 1,
  "repetitions": 3,
  "limits": { "maxUnits": 40, "maxCalls": 60, "maxTokens": 600000 },
  "maxTotalTokens": 6000000,
  "maxMinutes": 60,
  "executor": { "url": "http://127.0.0.1:5300", "tokenFile": "/path/to/host-token" },
  "configurations": [
    { "name": "codex", "discovery": { "provider": "codex" } },
    { "name": "codex checked by claude", "discovery": { "provider": "codex" }, "verification": { "provider": "claude" } }
  ]
}
```

```bash
dotnet run --project tests/Evaluation -c Release -- run --plan plan.json --allow codex --allow claude --output artifacts/evaluation-1
```

For `modelserver` and `opencode` a configuration also names its `model`, and the plan has `contextTokens` ([Model server](../operations/agents.md#model-server)).

`parallel` (1) is the number of questions at the same time. `Executor__MaxJobs` has to allow it.

The file alone is not enough, every provider is named in the command as well. An audit that could exceed `maxTotalTokens` is not started.

## Targets

Precision of at least 80 % and recall of at least 70 % in the report are a proposal. A target is **unverified** without models, with fewer than
three repetitions, or when an audit was not complete. See the [results](#results).

Few cases give wide intervals. A target that is met here is a reason to start a pilot, not a statement about other code.

## Results

One local model so far: `google/gemma-4-31b` in LM Studio through `modelserver`, for the analysis and for the check, context 65536, answers up to 4000
tokens, 4 questions at a time, 1 January 2027. Three repetitions of five scenarios, all 15 audits complete. **Both targets are missed.**

| Commit | What was new | Precision of the report | Recall | Correct code reported |
|---|---|---|---|---|
| `23db162` | Reasons first, types and callers for the check | 38.2 % (29/76) | 56.9 % (29/51) | 0/66 |
| `5c4e84d` | A profile leaves to the others what they look for | 52.0 % (26/50) | 51.0 % (26/51) | 0/66 |
| `c58821d` | Code outside of declarations can be reported, a stricter check | 37.5 % (27/72) | 52.9 % (27/51) | 0/66 |

- The differences in recall are smaller than the spread between repetitions. Nothing here proves that one version finds more than another.
- **No person has judged the claims without a label yet**, and until then they count as wrong: 45 of 72 in the last row. Most describe a labelled defect
  again under the rule of another profile. 11 say that the routes of the example API ask for no sign-in. That is true, and the labels are silent
  about it; before `c58821d` such claims were refused by mistake.
- By profile, the last row: reliability 18 of 18 claims right, security 8 of 23, correctness 1 of 27, contracts 0 of 4.
- The check hardly helps: it is the same model. It confirmed 74 of the 75 claims it was asked about.
- A right finding took 97 seconds and 27300 tokens on a laptop.

Parts of this repository were audited with the same model as well, without labels and therefore without numbers. Through `modelserver` every finding
it confirmed was wrong when it was compared with the code, and one doubt in its notes led to a real correction. Through `opencode` it can think
first: two units and three checks took 22 minutes, one answer had to be asked for again, and of two confirmed findings one was right (a wrong line
number in a message about the settings). That is too little to compare the two.

Codex, Claude Code and larger models have not been measured.
