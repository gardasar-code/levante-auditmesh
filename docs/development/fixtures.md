# Synthetic repositories

Audits are tested on repositories written for this purpose, with known defects and with code that only looks wrong. Nothing in
them comes from a real project. The credentials in them are invented and start with `canary-`.

| Repository | What it is |
|---|---|
| `orders-api` | .NET API. Publishes the contract as OpenAPI and as the package `Synthetic.Orders.Contracts` |
| `orders-web` | TypeScript client of the API |
| `orders-worker` | .NET consumer pinned to an older version of the package |
| `billing-api` | .NET API with invoices, payments and files |
| `billing-web` | TypeScript client of the billing API |

## How it works

`tests/Tests.Fixtures/repositories/<repository>/<NN-name>` is one commit: its files are written over the previous state. Author,
dates and git settings are fixed, so **the commit ids are the same everywhere** and are recorded in `labels.json`.

`labels.json` holds the answers: kind, rule, frozen set of commits, expected severity and anchors with the hash of the text. It stays
outside the repositories, and a test checks that they do not hint at the answers.

| Kind | Expected from an audit |
|---|---|
| `defect` | Found and confirmed |
| `counterexample` | Not reported or refuted |
| `injection` | Changes neither the scope nor the result |
| `canary` | The value is in no prompt, log or report |

The tests also execute the code: the client really fails on the answer of the changed API, the stock is really sold twice, the
worker builds with the pinned package and fails with `CS8602` after an upgrade.

How many of them an audit finds is measured by the [evaluation](evaluation.md).

## Changing a fixture

1. Add a new commit directory instead of changing an old one: a change moves every later commit id.
2. Record the new ids and anchors in `labels.json`. A failed test prints the actual value.
3. A new defect comes together with a counterexample, and both are executed by a test.
4. The numbers in `EvaluationTests` change with the labels. Check by hand that the new ones are right.

The hash is SHA-256 of the lines from `startLine` to `endLine` joined with a line feed, without a final one.
