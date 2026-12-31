# Threat review: repairs

Review of 2027-01-01 for [ADR-036](../adr/adr-036-repairs.md). It was done by the author of the change. **An independent review and the
decision of the owner are still needed** before repairs are published into real projects.

## What is new

| New ability | Who holds it |
|---|---|
| Writing a branch and a request into one project | The Host, with a token for this project only |
| Running changed code in the sandbox | The executor, as for a regression test: no network, no credentials |
| Letting a repair out | An administrator of the workspace (`Remediate`) |

## Threats

| Threat | Answer | Test |
|---|---|---|
| Hostile text in the repository makes the agent write a backdoor | Only source files of the evidence, 5 files, 200 lines, no invisible characters; an administrator reads the exact change; the request asks for a review like that of a stranger | `PatchBuilderTests` |
| A repair changes the pipeline, the build or the tests | Allowlist of extensions; names with a dot at the start, configuration files, scripts of builds and the directory of the tests are refused | `PatchBuilderTests` |
| A credential gets into a branch, or a removed one is overwritten | New lines that look like credentials and edits of lines with removed values are refused | `PatchBuilderTests` |
| Somebody without the right asks for, approves or withdraws | Rights `ManageRuns` and `Remediate`, checked before anything is read; every endpoint is asked with every role | `AccessMatrixTests`, `RepairTests` |
| An approval is used for another content | It names the SHA-256 of the artifact. The files are built again and compared by their git ids | `RepairTests` |
| The branch moved, or a file differs | The patch is outdated before the agent is asked, before the branch is written and before the request is opened | `RepairTests` |
| A person has a branch with the same name | It is compared with the patch and never overwritten | `RepairTests` |
| Withdrawing deletes the work of people | The branch stays when its last commit is not ours | `RepairTests` |
| A repeated or lost attempt writes twice | Lease and fencing in the database, a fixed name of the branch, a look at the server first | `RepairTests` |
| The source code gets into a public project | Refused unless `allowPublic` is set | `RepairTests` |
| Words of the agent mention people or command the server | The commit message has none of them; elsewhere they are plain text | `PatchTextTests` |
| An agent approves its own repair | There is no MCP tool for repairs | `AccessMatrixTests` |

Rollback: withdraw a published patch, or remove `repair.publish` from the settings. A waiting patch is then blocked. After a merge the people
of the repository revert the commit.

## What is left

- **A pushed branch starts the pipeline of the repository.** A runner with secrets would run code that a model wrote and only a person has
  read. The token should not be able to start privileged jobs, and such jobs should need an approval.
- The changed code runs together with the test and could forge its result.
- One administrator is enough. There is no rule for two persons, and the one who asked may approve.
- Between the last look at a branch and its removal somebody can push. Git servers offer no safe way to combine both.
- The commit is not signed by AuditMesh.
- GitHub and GitLab were only tested against stand-ins.
