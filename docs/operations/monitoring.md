[Русский](monitoring.ru.md) | **English**

# Monitoring

AuditMesh sends traces, metrics and logs with OTLP to a collector of your choice. Without an address it sends nothing, and there is
never telemetry to the authors.

```bash
# .env of Compose; otherwise the standard variable OTEL_EXPORTER_OTLP_ENDPOINT of Host, executor and portal
AUDITMESH_OTLP_ENDPOINT=http://collector.example.com:4317
```

Source code, prompts, answers of models, search texts and credentials are never in the telemetry. Names of repositories, workspaces, models
and external servers are: give the collector the same protection as a list of your projects.

## Alerts

The Host looks at its state every 30 seconds. An alert appears in the portal (System → State), in `GET /api/v1/system/state`, in the log
(`Alert … began`, `… ended`) and as the metric `auditmesh.alerts`. [Messages](webhooks.md#messages) tell about audits and not about these alerts:
set up the notification in your monitoring. The state keeps for 30 days when each alert began and ended.

| Alert (`status` of the metric) | Meaning | What to do |
|---|---|---|
| `schema_wrong` | The database does not fit the version | Look at the service `migrations`, see [Upgrade](deployment.md#upgrade) |
| `queue_stopped` | Work waits for more than 5 minutes and nobody does it | `docker compose logs host`; restart the Host. Leases end after a minute, nothing is lost |
| `queue_slow` | The first task waits for more than 2 hours | Fewer audits at once, or [more workers and higher limits](scaling.md) |
| `worker_refused` | A process runs and takes no work | System → State names the reason ([Several processes](scaling.md#when-a-process-takes-no-work)) |
| `workers_differ` | Processes have different versions or common limits | Give all of them the same version and the same `Queue` |
| `scheduler_late` | A planned moment passed without a start | Restart the Host and check the clock of the machine |
| `runs_blocked` | An audit waits for an operator | Its page names the reason. Remove it, then "Continue" |
| `agent_paused` | Calls of a provider are held back | System → Agents: credential, quota or a pause that ends by itself ([Agents](agents.md)) |
| `server_failing` | An external server did not answer for a day | System → External sources → Check ([External context](context.md)) |
| `delivery_failed` | A message or an approved issue could not be sent during the last day | `GET …/notifications` and `…/publications` name the reason: address, credential or permission ([Webhooks and messages](webhooks.md), [Issues](publishing.md)) |
| `low_space` | Less than 2 GB is free for evidence or for the mirrors of a process | System → State shows which disk. Free space, shorten the [retention](#retention) or `Sources__UnusedDays` |
| `retention_late` | Expired files are still there after two days | The log of the Host; usually the rights of the directory |

**A Host that does not run cannot raise an alert.** Watch `/health/ready` of the Host, the executor and the portal from outside.

## Metrics

Labels come from closed lists or from the settings of the installation, never from repositories.

| Metric | Labels | |
|---|---|---|
| `auditmesh.alerts` | `status` | 1 while the alert holds |
| `auditmesh.queue.tasks`, `auditmesh.queue.wait` | `state` | Tasks, and seconds the first one waits |
| `auditmesh.runs`, `auditmesh.findings` | `status` | Present numbers |
| `auditmesh.task.duration` | `stage`, `outcome` | Outcomes `retry`, `failed`, `lost` show trouble |
| `auditmesh.agent.call.duration` | `provider`, `outcome` | `rate_limit`, `quota`, `timeout` and others |
| `auditmesh.agent.tokens` | `provider`, `type` | Only what the provider reported. It is not a price |
| `auditmesh.context.call.duration` | `status` | Questions to external servers |
| `auditmesh.artifacts.size`, `.free`, `.removed` | | Bytes of evidence, free bytes, removed files |
| `auditmesh.sources.size`, `.free`, `.removed` | | Bytes of the mirrors of this process, free bytes, removed mirrors |
| `auditmesh.sandbox.isolated` | | Executor: 0 means that it refuses jobs |
| `auditmesh.sandbox.job.duration` | `recipe`, `outcome` | Executor |

Metrics of .NET, HTTP and PostgreSQL come with them. If the state cannot be read, the numbers disappear instead of staying at the last value.

## Traces

**One audit is one trace**, also when it waits for days or the Host restarts. Its number is `traceId` of the run in the API. Under `audit.run` are
the stages (`audit.analyze`, …) with run, task and attempt, and under them `source.acquire`, `invoke_agent …`, `context.ask` and the
job of the executor. The request that started the audit is linked. An error has only its kind.

`OTEL_TRACES_SAMPLER_ARG=0.1` keeps a tenth of the traces, always whole ones.

## Retention

| Data | Kept |
|---|---|
| Reports and evidence files | 180 days, `Retention__EvidenceDays` changes it for new files |
| Questions and answers of agents | Not kept. `Retention__ExchangeDays`, 1 to 30, [keeps them](#questions-and-answers-of-agents) |
| Evidence of a finding that is open, accepted or hidden | As long as the finding is in this state |
| Findings with their history, runs with their steps and calls, the audit trail | Without a limit |
| Statements of agents, requests of programs, results of commands, questions to external sources, uploaded results of tools, plans and messages | Without a limit. Statements and uploads can quote source code: the database needs the same protection as the repositories |
| Mirrors of repositories | [30 days after the last use](#mirrors-of-repositories) |

The Host removes expired files every hour, at most 500 at a time. The row with the hash stays, and the API answers `410`. Backups have their own life:
delete old ones yourself.

### Questions and answers of agents

To find out why a model answered badly, set `Retention__ExchangeDays=7` for every process of the Host. From then on each call keeps what was
sent and the answer as it came. An administrator with access to all repositories of the audit opens it in the portal, in "Usage" of the
audit.

- The files contain **source code**. Values that look like credentials are removed, an unusual one can stay. Switch it off when you are done: 0 is the
  default.
- They are in the same directory as the evidence, so a backup contains them.
- A full disk does not stop an audit. The call then has no question and answer, and the trace has the event `exchange.lost`.

### Mirrors of repositories

Every process measures its mirrors every five minutes and removes those nobody has used for `Sources__UnusedDays`, 30 by default. So the mirror of a
repository that left the settings, or got another address, goes by itself. A mirror in use is locked and stays, however old it is.

- A removed mirror is fetched again when an audit needs it. A commit the server no longer hands out, for example after a rewritten branch,
  is then lost: the next audit checks the whole repository, and a [repair](repairs.md) of that commit fails. Keep the days longer than your repairs wait.
- The lock works between processes of one machine. Do not share the directory over a network.
- The small `.lock` files stay. Delete them only together with the directory, while the Host is stopped.

## If a secret or source code got out

1. **Revoke the credential first.** Redaction recognizes usual forms only, so removing a text does not replace it.
2. Stop the way out: remove the token in `config/host.json`, stop the external server (System → External sources), or `docker compose stop
   host portal`.
3. Find out what was read: System → Commands shows changes and refused attempts. Reading is not recorded there; the traces of the requests show it.
4. A secret in a repository: change it, remove it from the code, then audit again. Old evidence keeps the excerpt that was stored: delete the file
   `<Artifacts>/<workspace>/<first two characters>/<sha256>`. The API then reports the evidence as damaged. Findings hold short excerpts in the
   database, and backups hold both.
5. A defect of AuditMesh itself: report it as described in [SECURITY](../../SECURITY.md), without the secret.

## Limits

- The metrics of the installation come from the Host alone, also when there are workers.
- An audit that was running during a crash goes on after at most a minute. The interrupted question to a model can be paid twice.
- Tested with an evidence directory that cannot be written, lost database connections, stopped executor, provider and Host. Not tested: long operation under load
  and a database that runs out of space.
- There are no prepared dashboards.
