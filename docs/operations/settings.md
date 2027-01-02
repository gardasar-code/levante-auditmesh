[Русский](settings.ru.md) | **English**

# Settings

What is audited is described in one YAML file. [Example](../examples/auditmesh.yaml). The path is set by `Settings__File`.

```bash
dotnet Levante.AuditMesh.Host.dll validate auditmesh.yaml
```

The Host checks the file at the start and **does not start with an invalid one**. A message names the line and the key. An unknown key
is an error. A change needs a restart.

## Keys

| Key | Meaning |
|---|---|
| `schemaVersion` | `1` |
| `defaults` | `provider`, `branch`, `timeZone`, `profiles`, `exclude` for everything below. The same section is allowed in a workspace |
| `workspaces[].id` | The border of access rights |
| `workspaces[].provider`, `model` | Who analyzes. Without a model the provider chooses |
| `workspaces[].agents` | [Other agents](agents.md#who-does-what) for profiles, for the check and for single runs |
| `workspaces[].limits` | `maxUnits` 40, `maxFiles` 20000, `maxFileBytes` 262144, `maxUnitBytes` 409600, `maxCalls` 300, `maxTokens` 3000000. What does not fit is reported as not checked |
| `repositories[].source` | `kind: local` with an absolute `path`, or `kind: remote` with `url` (https, ssh) and `credentialsRef` |
| `repositories[].branch` | `main` by default |
| `repositories[].profiles` | `correctness`, `reliability`, `contracts`, `security`. All by default |
| `repositories[].exclude` | Patterns, **added** to the inherited ones. `bin`, `obj`, `node_modules`, `dist` and `.next` are always excluded. An excluded file is neither checked nor sent to an agent as documentation |
| `repositories[].tests` | [Regression tests](tests.md) in a sandbox: `recipe`, `directory`, `framework`. Without it no code of the repository is executed |
| `repositories[].repair` | [Repairs](repairs.md) written by an agent. `publish` allows to send them to the project. Without this section nobody can ask for one |
| `groups[]` | Repositories that are audited together; `maxGraphDepth` from 1 to 5 |
| `relationships[]` | Known dependencies: `provider`, `consumer`, `type` (`nuget`, `msbuildSdk`, `npm`, `http`, `grpc`, `kafka`, `configuration`), `contract` |
| `contextServers[]` | [External sources of context](context.md) |
| `alertSources[]` | [Static analysis tools](alerts.md) whose results may be uploaded |
| `publishTargets[]` | [Issue trackers](publishing.md) for findings |
| `webhooks[]` | [Git servers](webhooks.md) that may start an audit |
| `notifications[]` | [Receivers](webhooks.md#messages) of short messages |
| `schedules[]` | `cron` in the Quartz format with seconds, `timeZone`, `mode` (`full`, `incremental`, `crossRepository`), `group` or `repositories`, `enabled` |

Providers are `fake`, which calls no model, `codex`, `claude`, `opencode` and `modelserver`. The last two need a `model`. The real ones also have to be [enabled](agents.md#enable-an-agent) in the installation.

## Access to sources

The installation decides what can be read at all. Without these settings every source is refused.

| Variable | Meaning |
|---|---|
| `Sources__LocalRoots__0` | A directory with local repositories. Mount it read-only |
| `Sources__AllowedHosts__0` | A git server, with a port when it is not the usual one |
| `Sources__SecretsDirectory` | One file per credential, named like it. For https it holds a token or `user:token`, for ssh a private key |
| `Sources__CertificateAuthorityFile`, `Sources__KnownHostsFile` | Certificates of a private authority; public keys of ssh servers |
| `Sources__CacheDirectory` | Mirrors. Every machine needs a directory of its own on a local disk. Can be deleted while the Host is stopped, they are filled again |
| `Sources__UnusedDays` | [A mirror nobody used](monitoring.md#mirrors-of-repositories) for so many days is removed. 30 |
| `Sources__Timeout` | Limit of one git call, `00:10:00` |

- Only **committed** files of the branch are audited. The source itself is never changed, not even by a fetch.
- A run looks at fixed commits, also when the branch moves in the meantime.
- An incremental run becomes a full one when there is no finished audit of the branch or its history was rewritten. The run says why.
- Links are not followed, submodules are not loaded. Worktrees and repositories that borrow objects from others are refused.
- The size of the mirrors is not limited yet. Watch the free space.

## What a run looks at

- A **unit** is a set of neighboring files of one project and one profile. A run takes at most `maxUnits` of them.
- C# and TypeScript/JavaScript are analyzed. Tests, documents and project files serve as evidence. Generated, binary, empty and too
  large files are left out.
- Units that nobody has checked yet go first, then those with a higher risk. Risk only sets the order and says nothing about defects.
- What does not fit is **deferred**, and the next run takes it first. Every file that is not analyzed is counted under a reason.
- An incremental run skips units whose files and profile version were already checked to the end.
  A cancelled or failed run does not count, and neither does a unit with a statement that got no answer. A new version of a profile makes them due again.
- The profile `contracts` works on [links between repositories](graph.md).

## Schedules

- One planned moment gives one run, also when the event arrives twice. After a downtime a schedule gets **one** catch-up run.
  The portal and `GET /schedules` (`missed`) say for a week how many moments passed and why.
- When the clocks change, a nightly run still happens once: a missing 02:30 becomes 03:00, a repeated 02:30 is used once.
- Operators can create more schedules in the [portal](portal.md#schedules). They are kept in the database, name only repositories and groups of
  this file, and stop when those are gone. When both have the same id, the file wins.
- A pause is not made up for: missed moments are skipped.
- Runs of one workspace that share a repository wait for each other. A manual run goes up to ten minutes ahead of the queue.

`Queue__Workers` (2) limits the tasks of one process, `Queue__AgentLimit` (2) the tasks that use an agent in all processes.

| State | Meaning |
|---|---|
| Queued, Running | Waits for a worker, is being executed |
| Deferred | Continues by itself, for example after a quota is renewed |
| Blocked | Needs an operator, then "resume" |
| Partial | Finished with gaps; the reason and the report name them |
| Succeeded | Everything planned was checked. It does not mean that the code has no defects |

## Credentials and variables

- A credential is written as `secret:name`. A value, also inside a URL, is refused, and the message does not repeat it.
- `${AUDITMESH_VAR_NAME}` is replaced from the environment. Other variables are refused, so that the file cannot copy a password of the
  process into stored settings.

## Removing

A repository, a schedule or a workspace that is no longer in the file becomes inactive. Its findings and history stay. A schedule
paused by an operator stays paused after a change of the file.
