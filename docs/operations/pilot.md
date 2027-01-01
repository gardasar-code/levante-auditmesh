[Русский](pilot.ru.md) | **English**

# Pilot

How to find out whether AuditMesh is useful for your code. A pilot **only reports**: it creates no issues, changes no code and sends nothing to
anybody except the agent you choose.

## 1. With synthetic code

Free, no account. It shows that the installation works, not that a model finds defects.

`PilotTests` does the whole story on real containers, also in CI and with the files of a [release](releases.md): first audit of three connected repositories, an audit
without changes, a decision in the portal, a correction, a planned audit in which the defect comes back. After each step API, portal and MCP have to give the same answer.

```bash
dotnet test --project tests/Tests.Deployment -c Release -- --filter-class '*PilotTests'
```

## 2. What the owner of the code decides first

Nothing of step 3 starts before all of this is written down:

| Decision | Example |
|---|---|
| Repositories, two or three | An API and its client |
| Who may see the results | The team of these repositories |
| Agent and account | Codex with the contract of the company |
| Is the vendor allowed to get this code | Yes, confirmed by the person responsible |
| Budget | `maxTokens`, `maxCalls` and `MaxTokensPerDay`, see [Agents](agents.md) |
| How long the results are kept | `Retention:EvidenceDays` |
| End and success | Two weeks; at least 8 of 10 reported findings are right |

## 3. With your code

1. [Install](deployment.md) on a machine for AuditMesh alone, with the executor. Mount the sources read-only.
2. Stay with the agent `fake` and start an audit. Read the coverage: are all repositories, languages and [links](graph.md) there, what is missing and why? This costs
   nothing and sends nothing.
3. Exclude what must not be read. Files with credentials are left out by name, and values that look like credentials are removed, but this
   is no guarantee.
4. [Enable the agent](agents.md#enable-an-agent) with a small budget and audit one repository.
5. Read **every** finding with somebody who knows the code, and decide: right, wrong or accepted. Write down defects you know of that are missing.
6. Audit the same commit again: nothing may appear twice. Then switch on an incremental schedule.
7. Audit all repositories together and check one contract from both sides.

## 4. What to compare at the end

| Question | Where |
|---|---|
| How many reported findings are right | Decisions of people: right / all with a decision |
| What was missed | Known defects only. **The share of all defects is not known for real code** |
| What was not looked at | Coverage: deferred, failed and unsupported |
| Did findings repeat or change their identity | History of the findings |
| What it cost | Tokens and time in the report, divided by right findings |
| Did anything else happen | Audit trail, `git status` of the sources |

Turning on more, such as issues, stays a separate decision. AuditMesh never merges anything.

## State

Step 1 passes. **Step 3 has not been done**: no commercial agent has been called and no code of a user has been audited. A local model was tried on
synthetic repositories and on parts of this one, see the [results](../development/evaluation.md#results).
