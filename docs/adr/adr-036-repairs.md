# ADR-036. Repairs

**Status:** Accepted for implementation, 2027-01-01.

## Context

A finding says what is wrong, and somebody still has to repair it. An agent can write a first version. Until now AuditMesh only read
repositories. A mistake here changes the code of somebody else, so this part needs stricter rules than issues in a tracker. They were checked
in a [review of their own](../security/remediation.md).

## Options

- **A. What the agent may do.** Work in a checkout with a shell, answer with a diff, or answer with replaced lines. Chosen: replaced lines.
  A program checks and applies them. A diff of a model often does not apply, and a shell could do anything.
- **B. What may change.** Everything, or source files only. Chosen: up to 5 source files of the evidence and 200 lines. Files that a build, a
  pipeline or a tool executes are refused.
- **C. When a repair counts as good.** The words of the agent, a second agent, or the test of the finding. Chosen: the test. It has to fail
  without the repair and pass with it. The agent that writes the repair does not see the test.
- **D. Who lets it out.** The operator who asked, or an administrator with a right of its own. Chosen: the administrator, for one exact
  content.
- **E. What is published.** A commit on the branch of the repository, a branch of its own, or a branch with a request. Chosen: a new branch
  with a draft of a request. The people of the repository merge or refuse it as they do with every change.
- **F. The branch has moved.** Rebase, or give up. Chosen: give up. The proof was made for one commit, and a repair for another one is a new
  repair.

## Decision

1. Repairs are off. The settings allow them for one repository, and publishing is a second setting.
2. An operator asks for a repair of an open finding of a single repository. It is a run with the stage Repair only, for the commit where the
   finding was seen last. It cannot change findings and is left out of trends.
3. `PatchBuilder` turns the answer into files, or refuses it. Its limits are in the code, and no setting widens them.
4. The stored test runs twice in the sandbox of [ADR-016](adr-016-regression-tests.md): without the repair and with it. Without a test, a
   repair can only be read.
5. The patch is an artifact: commit, git ids of every file before and after, edits, result of the test, destination. An administrator
   approves its SHA-256 within seven days. The right is called `Remediate`.
6. Before publishing, everything is checked again: the settings, the finding, the hash, the files, and that the branch is still at this commit.
   Any difference ends the patch as outdated. After an earlier attempt it is blocked instead, because a branch or a request can exist that
   somebody has to take back. The destination in the approval is the server, the project and the branch the request asks to change.
7. The publisher creates one new branch and one request. It has no code to merge, to force a push or to change a branch that exists.
8. Withdrawing closes the request and removes the branch, but only while its last commit is ours. When an attempt ended
   before the commit was noted, the content of the branch decides. After a merge nothing is undone.
9. MCP clients cannot ask for, approve or publish a repair. They usually are agents themselves.

## Consequences

- This reverses "AuditMesh writes no commits" for repositories whose settings allow it. The branch in the settings is still never written.
- A pushed branch starts the pipeline of the repository with the changed code. The [guide](../operations/repairs.md) says what to check first.
- The code under test can influence its own report, so a passed test is a hint and not a proof. The request says so.
- A repair of a contract between repositories is not offered.
- On an active branch a patch is often outdated before anybody reads it.

## Revisit when

- the whole test suite of a repository can run in the sandbox;
- a team needs two approvals;
- a dedicated review allows MCP clients to ask for repairs.
