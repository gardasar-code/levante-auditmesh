# Load and failover

`tests/LoadTest` answers two questions: what does the queue cost, and what is lost when processes die? Decisions are in
[ADR-034](../adr/adr-034-scale-out.md), the last numbers in [Several processes](../operations/scaling.md#measured).

```bash
# Needs Docker for PostgreSQL. No agent and no other server is called. Takes about two minutes.
dotnet build -c Release
dotnet run --project tests/LoadTest -c Release --no-build -- run --output artifacts/load.md
```

| Part | What it does |
|---|---|
| Queue | The real queue with tasks that only wait, 1 to 64 at the same time |
| Processes | Real processes with the command `worker` audit synthetic code. Some are killed (`SIGKILL`) in the middle of a task and replaced |

Exit code 2 means a violation: a task without exactly one result, a task taken from a living process, an audit that did not succeed, or
different findings for the same code. Time is never a reason to fail, because it depends on the machine.

`WorkerTests` runs a small version of both parts in CI.
