[Русский](scaling.ru.md) | **English**

# Several processes

One Host is enough to begin with: first raise `Queue__Workers` and `Queue__AgentLimit`. Add workers when the machine is the limit or when
the work has to go on without the Host.

A worker is the same image with the command `worker`. It takes tasks, sends messages and approved issues and runs schedules. It has no API,
no MCP server and does not read `auditmesh.yaml`: the Host does that. Decisions are in [ADR-034](../adr/adr-034-scale-out.md).

## Start

In `.env`:

```bash
COMPOSE_PROFILES=database,workers
AUDITMESH_WORKERS=2
```

Then `docker compose up --detach --wait`. System → State lists the processes and whether they take work.

On another machine start the same image with `worker` and give it what the Host has: `config/host.json`, the password of the database, the
credentials and access to the executor. It also needs:

| | Why |
|---|---|
| The same `Artifacts__Directory` | Evidence and reports of all processes are in one directory, for example on NFS |
| Its own `Sources__CacheDirectory` | Mirrors are only a cache and are filled again |
| A synchronized clock (NTP) | At 5 seconds of difference from the database a worker stops |
| Sources it can reach | Local paths have to be the same. A git server has to hand out a commit by its number; GitHub and GitLab do |

> Compose and the tests run all processes on one machine. An installation on several machines has not been tried.

## Limits

The section `Queue` of `config/host.json`. **Everything but `Workers` and `PollDelay` counts for the whole installation and has to be the same
everywhere**; otherwise `workers_differ` appears.

| Setting | Default | |
|---|---|---|
| `Queue__Workers` | 2 | Tasks of this process at the same time, up to 64. 0: the Host takes no tasks |
| `Queue__AgentLimit` | 2 | Tasks with an agent in all processes |
| `Queue__WorkspaceLimit` | none | Tasks of one workspace in all processes |
| `Queue__MaxWaitingRuns` | 100 | Waiting audits of one workspace. One more gets `429`, a schedule is skipped and logged |
| `Queue__Lease` | 1 minute | After this time without a sign of life another process takes the task. At least 5 seconds |

`Agents__Limits__<provider>__MaxConcurrent` limits the same calls once more ([Agents](agents.md)): the smaller number wins. A free slot goes
to the workspace with the least running work, so a long audit does not hold up the others.

The rate limits of the API and MCP belong to the Host alone.

## When a process takes no work

`docker compose logs worker` and System → State name the reason. The process looks again every 10 seconds and goes on by itself.

| Reason | What to do |
|---|---|
| `SchemaDifferent` | The version of the process does not fit the database. During an upgrade this is right |
| `StorageDifferent` | The process sees other evidence files, cannot write there, or the file `.installation` is damaged. Fix the mount |
| `ClockWrong` | Synchronize the clock |

The files were moved without `.installation`, or are lost for good? Remove a damaged `.installation`, then declare the directory of the Host the right one:

```bash
docker compose run --rm --no-deps host adopt-storage
```

Evidence that is not there is reported as damaged. Findings and decisions stay.

## A process dies

Another one takes its tasks when the lease has ended. A late result of the lost process is refused. Nothing is stored twice, but an
interrupted question to a model can be paid twice.

## Upgrade and way back

As described in [Installation](deployment.md#upgrade), with workers too:

1. `./backup.sh`.
2. Set the version, then `docker compose up --detach --wait`. When the schema has changed, old processes take nothing more.
3. Back: `docker compose stop host worker portal`, the old version in `.env`, `./restore.sh <backup> --replace`, start.

Workers on other machines are stopped before the backup is restored and are started again with the right version. `restore.sh` sees only those of its own machine.

**The first upgrade to a version with workers:** stop the old Host before you start workers. It does not know the rules above.

## Measured

`tests/LoadTest`, [how to run it](../development/load-test.md). Measured on 2026-12-31 on macOS 27.2 with an ARM processor of 18 cores and 68 GB of memory, with PostgreSQL 18.7 in Docker on the same machine. Every task of the queue waits for 200 ms.

| Slots | Tasks | Tasks per second | Time spent on work | Claim, 50 % | Claim, 95 % | Executed twice |
|---|---|---|---|---|---|---|
| 1 | 96 | 4.6 | 93 % | 6.1 ms | 10.4 ms | 0 |
| 4 | 96 | 17.4 | 87 % | 8.3 ms | 18.5 ms | 0 |
| 16 | 384 | 66.7 | 83 % | 11.6 ms | 25.1 ms | 0 |
| 32 | 768 | 136.0 | 85 % | 5.3 ms | 30.1 ms | 0 |
| 64 | 1536 | 205.7 | 64 % | 71.4 ms | 158.1 ms | 0 |

"Time spent on work" is the share of time the slots did not lose to the queue. A real agent needs minutes instead of 200 ms, so the queue is not the limit.

Real processes with two tasks each, a lease of 15 seconds, synthetic code. The last row kills six processes in the middle of a task:

| Processes | Killed | Audits | Seconds | Tasks begun again | Longest takeover | Violations |
|---|---|---|---|---|---|---|
| 1 | 0 | 24 | 10.2 | 0 | 0.0 s | none |
| 2 | 0 | 24 | 6.2 | 0 | 0.0 s | none |
| 4 | 0 | 24 | 5.3 | 0 | 0.0 s | none |
| 4 | 6 | 24 | 17.8 | 11 | 15.1 s | none |

A violation is a lost, unfinished or doubled result, a task taken from a living process, or different findings for the same code. These numbers describe this machine and
the fake agent. They do not promise anything about yours.
