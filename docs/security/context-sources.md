# Review: sources of context

Review of 2027-01-01 for [ADR-037](../adr/adr-037-context-sources.md), done by the author of the change. It covers the three kinds of
sources. **It does not cover any product:** none was tested, and none is recommended. Every real server needs the list below.

## The kinds

| | `schemas` | `documentation` | `code` |
|---|---|---|---|
| Learns at most | Names of contracts and of both repositories | The same, names of repositories and profiles | Names of repositories and profiles, commits, directories |
| Never learns | Source code, findings, people, credentials of others | The same | The same |
| Worst answer | A wrong schema hides a broken contract | "This is intended" hides a defect | A description of another commit |
| What limits it | An answer proves nothing, the verifier never sees it | The same | The same |
| License of | The schemas | The documents | The index and the code in it |

## Threats

| Threat | Answer | Test |
|---|---|---|
| The server changes after the approval | Digest of the description, version and end of the approval | `ContextSourceTests`, for every kind |
| It learns more than it should | A closed list of placeholders for each kind; the arguments belong to the approval | `SettingsTests`, `ContextSourceTests` |
| It learns about other repositories | `repositories` | `ContextSourceTests` |
| It gets the credential of a caller or of another server | Every server has its own file; the credential of a caller is never read here; shared ones are refused | `ContextSourceTests`, `SettingsTests` |
| An approval is taken back while audits run | The current settings and the switch in the portal are read before the questions | `ContextSourceTests`, `ManagementTests` |
| The answer gives orders to the agent | It is data, the instructions are separate, and nothing it says becomes a finding without lines of the code | `ContextTests` |
| It leads the Host into the own network | Allowed hosts, check of the resolved address, no redirects | `ContextTests` |
| Its answers are kept forever | They are removed like other evidence, only the record of the question stays | `ContextSourceTests` |
| Somebody installs a server from a registry | There is no such function | |

## Before you approve a server

1. **License and terms.** May you use the server and store its answers for the time of the retention? May they be sent to the provider of
   your agents? For an index: which license has the code in it? Write the result into `license`.
2. **Who runs it,** and who can change it? Does it keep the questions? For `code` they show what you audit, and when.
3. **What leaves.** Read the arguments you are going to approve. Leave out every one that the tool does not need.
4. **The credential.** Read access only, made for AuditMesh, for this server only.
5. **The tools.** Run `discover` and read each description. Approve single tools, not everything.
6. **The end.** Choose `approvedUntil` so that somebody repeats this list, for example after six months.
7. Try it on one repository without anything secret first, and read the stored answers.

To take it back: stop the server in the portal, then remove it from the settings and revoke the credential. Stored answers stay until their
retention ends.

## What is left

- The version and the hints of a tool are statements of the server.
- An answer can be wrong on purpose. It cannot create a finding, but it can persuade an agent to overlook one.
- Only synthetic servers were tested, and no real model has seen such answers.
