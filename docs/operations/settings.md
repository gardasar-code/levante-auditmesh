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
| `workspaces[].limits` | `maxUnits` 40, `maxFiles` 20000, `maxFileBytes` 262144, `maxUnitBytes` 409600. What does not fit is reported as not checked |
| `repositories[].source` | `kind: local` with an absolute `path`, or `kind: remote` with `url` (https, ssh) and `credentialsRef` |
| `repositories[].branch` | `main` by default |
| `repositories[].profiles` | `correctness`, `reliability`, `contracts`, `security`. All by default |
| `repositories[].exclude` | Patterns, **added** to the inherited ones. `bin`, `obj`, `node_modules`, `dist` and `.next` are always excluded |
| `groups[]` | Repositories that are audited together; `maxGraphDepth` from 1 to 5 |
| `relationships[]` | Known dependencies: `provider`, `consumer`, `type` (`nuget`, `msbuildSdk`, `npm`, `http`, `grpc`, `kafka`, `configuration`), `contract` |
| `schedules[]` | `cron` in the Quartz format with seconds, `timeZone`, `mode` (`full`, `incremental`, `crossRepository`), `group` or `repositories`, `enabled` |

The only provider today is `fake`: it calls no model.

## Credentials and variables

- A credential is written as `secret:name`. A value, also inside a URL, is refused, and the message does not repeat it.
- `${AUDITMESH_VAR_NAME}` is replaced from the environment. Other variables are refused, so that the file cannot copy a password of the
  process into stored settings.

## Removing

A repository, a schedule or a workspace that is no longer in the file becomes inactive. Its findings and history stay. A schedule
paused by an operator stays paused after a change of the file.
