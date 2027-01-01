# Threat review: repairs

Review of 2027-01-01 for [ADR-036](../adr/adr-036-repairs.md). It was done by the author of the change. For #51
a second reviewer, an AI agent that had not seen the change before, read the code without running it. It found no way to publish something
else than the approved content, and seven defects, which are corrected ([below](#second-review)). **A review by a person and the decision of the
owner are still needed** before repairs are published into real projects.

## What is new

| New ability | Who holds it |
|---|---|
| Writing a branch and a request into one project | The Host, with a token for this project only |
| Running changed code in the sandbox | The executor, as for a regression test: no network, no credentials |
| Letting a repair out | An administrator of the workspace (`Remediate`) |

## Threats

| Threat | Answer | Test |
|---|---|---|
| Hostile text in the repository makes the agent write a backdoor | Only source files of the evidence, 5 files, 200 lines, no characters that are invisible or look like a space; an administrator reads the exact change; the request asks for a review like that of a stranger | `PatchBuilderTests` |
| A repair changes the pipeline, the build or the tests | Allowlist of extensions; names with a dot at the start, known names of configuration, builds and tests, and the directory of the tests are refused | `PatchBuilderTests` |
| A credential gets into a branch, or a removed one is overwritten | New lines that look like credentials and edits of lines with removed values are refused | `PatchBuilderTests` |
| Somebody without the right asks for, approves or withdraws | Rights `ManageRuns` and `Remediate`, checked before anything is read; every endpoint is asked with every role | `AccessMatrixTests`, `RepairTests` |
| An approval is used for another content | It names the SHA-256 of the artifact. The files are built again and compared by their git ids | `RepairTests` |
| The request goes to another server or branch than at the approval | The destination names the server, the project and the branch | `RepairTests` |
| The branch moved, or a file differs | The patch is outdated before the agent is asked, before the branch is written and before the request is opened | `RepairTests` |
| A person has a branch with the same name | It is compared with the patch and never overwritten | `RepairTests` |
| Withdrawing deletes the work of people | The branch stays when its last commit is not ours | `RepairTests` |
| An attempt fails half way, and its branch or request is forgotten | Whatever has begun can be withdrawn, and the content tells whether a branch is ours | `RepairTests` |
| A request from a fork uses the name of our branch | Only requests from the project itself count | `RepairTests` |
| A repeated or lost attempt writes twice | Lease and fencing in the database, a fixed name of the branch, a look at the server first | `RepairTests` |
| The source code gets into a public project | Refused unless `allowPublic` is set | `RepairTests` |
| Words of the agent mention people or command the server | The commit message has none of them; elsewhere they are plain text | `PatchTextTests` |
| An agent approves its own repair | There is no MCP tool for repairs | `AccessMatrixTests` |

Rollback: withdraw a published patch, or remove `repair.publish` from the settings. A waiting patch is then blocked. After a merge the people
of the repository revert the commit.

## Second review

| Defect | Correction |
|---|---|
| A branch or a request of an attempt that failed half way was not removed by a withdrawal, or the patch ended as outdated while its request was open | Every attempt counts as "something can be outside"; the content of the branch is compared |
| Letters that fonts draw as nothing passed the check for invisible characters | They are refused, and so is every space but the ordinary one |
| The approval did not name the branch the request goes to, nor the path of the server | Both belong to the destination |
| Tests outside the directory of the settings, and some known files of tools, could be changed | They are refused. The list of tools cannot be complete |
| A request from a fork could be taken for ours | The project of the branch is compared |
| A process of an old version could store a result after a migration | The schema is checked before a result is stored |
| Two workspaces, or two addresses of one host, could share a credential for external context | Such settings are refused |

The reviewer did not read the gateway of the executor, migrations, the cluster of the scheduler, the retention of patches and most of the portal.

## What is left

- **A pushed branch starts the pipeline of the repository.** A runner with secrets would run code that a model wrote and only a person has
  read. The token should not be able to start privileged jobs, and such jobs should need an approval.
- The changed code runs together with the test and could forge its result.
- One administrator is enough. There is no rule for two persons, and the one who asked may approve.
- Between the last look at a branch and its removal somebody can push. Git servers offer no safe way to combine both.
- The commit is not signed by AuditMesh.
- GitHub and GitLab were only tested against stand-ins.
