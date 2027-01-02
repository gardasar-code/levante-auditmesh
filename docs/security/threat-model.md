# Threat model

What AuditMesh protects, from whom and with what. The state of every measure is named: **done** is in the code and tested,
**planned** has an issue. Decisions are in [ADR-007](../adr/adr-007-execution-sandbox.md),
[ADR-008](../adr/adr-008-shared-access-and-contracts.md) and [ADR-009](../adr/adr-009-portal-and-identity.md).

## What is protected

1. Source code of the analyzed repositories and everything derived from it: findings, excerpts, graph.
2. Credentials: git, model providers, external MCP servers, database.
3. The machine AuditMesh runs on and the network around it.
4. The truth of the result: a report must not hide what was not checked.
5. The provider budget.

## Who is not trusted

- **The author of any text in an analyzed repository.** Code, comments, documentation, file names and commit messages can hold
  instructions for a model.
- **A model and its command-line agent.** The output is a candidate in a fixed schema, never a command.
- **An external MCP server.** Its tool descriptions can change after the approval.
- **A user of another workspace.**
- **A web page open in the same browser** as the portal.

The administrator of the machine and of the database is trusted. A compromised operating system is out of scope.

## Threats and measures

| Threat | Measure | State |
|---|---|---|
| A caller reads or changes another workspace | Every use case requires an access context; an object outside the scope looks missing | Done; a test asks every endpoint and tool for hidden objects (#34) |
| One interface is weaker than another | One command executor for REST, portal and MCP; endpoints are closed unless opened explicitly | Done; a test compares MCP with REST |
| A stolen configuration file gives access | Access tokens are stored as SHA-256, other credentials only as `secret:name` references | Done |
| A repeated or outdated request changes state twice | Idempotency key with a content hash, expected version | Done |
| Nobody knows who did it | Audit trail of accepted and denied commands | Done |
| The local installation is reachable from the network | Host and executor refuse to listen outside loopback. In Compose they may, ports are published for the machine only | Done |
| A process of the installation is taken over | No root, no capabilities, read-only file system, limits, separate networks; only the executor has the socket ([ADR-022](../adr/adr-022-delivery-with-compose.md)) | Done, a test reads the description (#33) |
| Somebody who can inspect containers or read logs gets a secret | Secrets are mounted files, not variables | Done, a test looks for them (#33) |
| A foreign image with our name is downloaded | A missing image is an error; base images by digest | Done (#33) |
| DNS rebinding from a web page | List of allowed host names | Done |
| Script injection takes the credential | The browser holds only an encrypted `HttpOnly` cookie; scripts only with a nonce; changes only from the own origin | Done; browser tests look for the token in the page |
| Text in a repository steers the agent | Text is data: scope, tools, network and prompts come from the policy only | Done for the pipeline (#13, #14) and the sandbox (#22) |
| The agent reads secrets or the host | A disposable container without them; the credential of the provider stays in the gateway | Done, tested with hostile programs (#22) |
| The agent sends source code out | A network with nothing but the gateway; the gateway calls fixed paths of one provider with one account | Done (#22). The provider itself gets what the agent sends |
| A job runs without isolation | The isolation is measured from inside before jobs are accepted; there is no other way to run one | Done (#22) |
| A job never ends or takes the machine | Limits on time, memory, processors, processes, disk and output; leftovers of a crash are removed at the next start | Done (#22) |
| Building the analyzed code attacks the host | A container without credentials and network | Done for regression tests (#25) |
| An update brings a manipulated agent | Known packages only, signature of the registry, no scripts, a rehearsal without a way out, no way to an older version ([ADR-018](../adr/adr-018-versions-of-agents.md)) | Done (#27). A vendor who signs something bad is not detected |
| Parallel calls or a broken provider use up the account | A reservation before every call, limits, a pause for everybody ([ADR-017](../adr/adr-017-budgets-and-circuit-breaker.md)) | Done (#26) |
| An approved external server turns hostile between two deployments | An administrator stops it at once, also for running audits; the portal cannot approve anything ([ADR-021](../adr/adr-021-management-in-the-portal.md)) | Done (#32) |
| A repository attacks git or the parser | Hooks, filters, external protocols and symbolic links are off; limits on size and time | Done (#10, #12) |
| A description of a contract exhausts the host or hides a break | No reference leaves the file; limits on depth, size and elements; what is not understood makes the result unknown ([ADR-033](../adr/adr-033-changes-of-contracts.md)) | Done, tested with endless and hostile files (#45) |
| A credential from the source gets into a report | [Redaction](#redaction) | Done; a test looks for planted secrets in the database, files, logs, traces and metrics (#34) |
| A client of MCP is talked into spending the budget or hiding a finding | Writing is off; a grant for each tool and token, taken back at once ([ADR-020](../adr/adr-020-writing-through-mcp.md)) | Done (#30). Whether a client asks its user is outside our control |
| A token for another service opens MCP | Exact audience, issuer, signature and time; the subject has to be in the settings; only `/mcp` | Done (#30) |
| An MCP server changes a tool after the approval | Approval by digest, a changed tool is not called ([ADR-014](../adr/adr-014-approval-of-external-context.md)) | Done |
| An MCP server leads into the internal network | Allowed hosts, check of the resolved address, no redirects | Done |
| Telemetry carries source code or credentials out | Only identifiers, closed lists and numbers; no trace headers to external servers ([ADR-023](../adr/adr-023-observability-and-retention.md)) | Done (#34) |
| An answer of an MCP server steers the agent or proves a false finding | It is data, the verifier does not get it, a finding needs lines of code | Done |
| Private code or a credential gets into a tracker | A person approves the exact texts; no lines of source, [redaction](#redaction); the target names its repositories ([ADR-026](../adr/adr-026-publishing-issues.md)) | Done (#38). The words still retell the code |
| A public or a wrong project gets the texts | A public project is refused unless the settings allow it; the project is a part of the approval ([ADR-031](../adr/adr-031-issue-trackers.md)) | Done (#43) |
| A tracker or its users mislead AuditMesh | Only issues of the own account count; states never change findings; answers are limited in size and their texts are not used | Done, tested with planted marks and foreign answers (#43) |
| Text of a finding mentions people or commands the tracker | Words are written as plain text | Done, tested with hostile words (#38) |
| Somebody sends false events of a git server | The signature is checked before anything is read; an event names only a commit; one repository and a daily number of audits ([ADR-030](../adr/adr-030-webhooks-and-notifications.md)) | Done, tested with forged, changed, old and repeated events (#42) |
| An uploaded result of a tool misleads the agents | Only approved tools and repositories; texts are shortened, redacted and marked as data; paths outside of the repository are dropped; the verifier never sees an alert ([ADR-032](../adr/adr-032-static-analysis-alerts.md)) | Done, tested with an agent that believes every alert (#44) |
| A stranger spends the budget or runs code with a pull request | Copies of the project are ignored; tests never run for a proposed change; it cannot change findings | Done (#42) |
| A message tells a chat about defects, or leads into the internal network | Numbers and ids only; allowed hosts, check of the resolved address, no redirects | Done (#42) |
| A failed check looks like "no problems" | Coverage is a part of the result; partial and failed runs do not resolve findings | Status rules done, reports in #16 |
| A further process loses or doubles results: another version, other files, a wrong clock, a lost connection | It takes work only after a check of all three, the schema is checked in every claim, and fencing refuses late results. A worker offers no API ([ADR-034](../adr/adr-034-scale-out.md)) | Done in #47 |
| A model server gets source code that must not leave, cuts a question, or answers in the name of another model | Only the operator names the address, and the sandbox reaches nothing else. A question over the set length is not sent, an answer to a part of it is refused. No provider replaces another ([ADR-035](../adr/adr-035-further-providers.md)) | Done in #48 |
| An agent writes hostile code into a repository | Off by default. Small changes of source files only, shown by a test, approved by an administrator for one content and one commit, published as a new branch, never merged ([review](remediation.md)) | Done in #49, second review in #51, review by a person open |
| An external source of documents or code learns too much, or its approval outlives its reason | Three kinds with closed lists of what they learn; version, license, repositories and an end of the approval; one credential per server ([review](context-sources.md)) | Done in #50 |

## Isolation

Three workloads never share a process, a credential or a network:

| Workload | Credential | Network |
|---|---|---|
| Git fetch | Read access to one repository | That git server |
| Analysis | One provider account | That provider |
| Tests | None | None |

The Host has the database password and nothing from this table. The [executor](../operations/executor.md) runs the workloads
([ADR-015](../adr/adr-015-executor.md)). A real agent has to be enabled in the installation
([ADR-019](../adr/adr-019-consent-to-real-agents.md)), and there is no setting that runs one on the host.

## Egress

The Host itself connects to PostgreSQL and, if configured, to the telemetry collector. Everything else is off by default and
becomes possible for one named destination at a time: a git server, a provider, an approved MCP server, a receiver of messages, the registry of packages. The resolved address and
every redirect are checked. Link-local, metadata and private ranges are blocked unless the host is approved explicitly.

There is no telemetry to the authors of AuditMesh.

## Access

Roles, scopes and configuration are described in [Access](../operations/access.md). Rules for code:

- A use case names the right it needs, never a role.
- "Not found" and "outside your scope" are the same answer, also in counts and in graph edges.
- The channel is recorded and never widens the access.
- Authorization is checked before the idempotency record is read: a repeated request of a caller who lost the role is denied.

## Redaction

`Redactor` replaces private keys, credentials in URLs, `Authorization` headers, tokens of known services and values assigned to
names such as `password` or `token`. It works in linear time.

**It is the last line of defense.** An unusual credential passes, and an ordinary literal may be removed. For this reason:

- logs, traces and metrics never contain source code, prompts, model output or tokens, redacted or not;
- an excerpt is stored only where evidence needs it, and is limited in length;
- whole questions and answers of agents are kept only when an installation asks for it, for at most 30 days and for administrators (ADR-039);
- the message of a validation error does not repeat the refused value.

## Versions of contracts

REST, MCP tools and the access configuration have a version each. `GET /api/v1/system` returns them. An unknown version of the
configuration and an unknown key in it stop the start. JSON with an unknown member is refused.

## Known gaps

- The executor can do everything the container engine can. Whoever takes it over has the machine: use a dedicated one or a rootless
  engine. A container shares the kernel with the machine; a stronger runtime can be set.
- Code under a regression test can write its own report. A test therefore never changes a verdict (ADR-016).
- Git still runs in the Host, not in a container of its own.
- After a crash of the executor a running sandbox goes on, within its limits, until the executor starts again. Its way to the provider
  closes with the time limit of the job.
- Local mode has no TLS and no limit on sign-in attempts. The token must be long and random.
- Agents belong to the installation: an administrator of any workspace can change their versions and see their total use. Teams that do not
  trust each other need separate installations (ADR-021).
- A command that was allowed and then failed is not in the audit trail.
- Reading is not in the audit trail, only commands and refused attempts are.
- No independent security audit has been performed.
