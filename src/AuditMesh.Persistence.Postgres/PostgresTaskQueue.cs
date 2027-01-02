using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

/// <summary>
/// The row of the run is locked first and the tasks after it, in every method. So two changes of one run never overlap and never wait
/// for each other in a circle.
/// </summary>
internal sealed class PostgresTaskQueue(AuditMeshDbContext database, TimeProvider time) : ITaskQueue
{
    public async Task AddAsync(Guid runId, IReadOnlyList<NewTask> tasks, CancellationToken ct)
    {
        foreach (var (position, task) in tasks.Index())
        {
            await database.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO auditmesh.tasks (id, run_id, stage, key, input, position, status, attempts, max_attempts, available_at, fencing)
                VALUES ({Guid.CreateVersion7()}, {runId}, {(int)task.Stage}, {task.Key}, {task.Input}::jsonb, {position}, 'Pending', 0, 3, {time.GetUtcNow()}, 0)
                ON CONFLICT (run_id, stage, key) DO NOTHING
                """,
                ct);
        }
    }

    public Task<ClaimedTask?> ClaimAsync(string worker, TimeSpan lease, ClaimLimits limits, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            // Claims go one after another: otherwise two workers could start two runs of the same repository or exceed the limit.
            await database.LockAsync("queue/claim", token);
            // A process that still runs after an upgrade takes nothing more.
            if (!await database.IsCurrentAsync(token))
            {
                return null;
            }

            while (true)
            {
                var now = time.GetUtcNow();
                var candidates = await database.Database.SqlQuery<Guid>(
                    $"""
                    WITH busy AS (
                        SELECT x.workspace, a.stage FROM auditmesh.tasks a JOIN auditmesh.runs x ON x.id = a.run_id
                        WHERE a.status = 'Leased' AND a.lease_expires_at > {now})
                    SELECT t.id AS "Value"
                    FROM auditmesh.tasks t JOIN auditmesh.runs r ON r.id = t.run_id
                    WHERE ((t.status = 'Pending' AND t.available_at <= {now}) OR (t.status = 'Leased' AND t.lease_expires_at <= {now}))
                      AND r.status IN ('Queued', 'Running', 'Deferred')
                      AND NOT (r.cancel_requested AND t.status = 'Pending')
                      AND (r.status = 'Running' OR NOT EXISTS (
                          SELECT 1 FROM auditmesh.runs o
                          WHERE o.workspace = r.workspace AND o.id <> r.id AND o.status = 'Running' AND o.repositories && r.repositories))
                      AND (t.stage NOT IN (3, 4) OR {limits.Agents} > (SELECT count(*) FROM busy WHERE stage IN (3, 4)))
                      AND {limits.Workspace ?? int.MaxValue} > (SELECT count(*) FROM busy WHERE workspace = r.workspace)
                    -- The workspace with the least work in progress comes first: a long audit of one cannot keep the others waiting.
                    -- A manual run goes ten minutes ahead of the scheduled ones and cannot push them back forever.
                    ORDER BY (SELECT count(*) FROM busy WHERE workspace = r.workspace), r.created_at - CASE r.trigger WHEN 'Manual' THEN interval '10 minutes' ELSE interval '0' END, t.stage, t.position, t.key
                    LIMIT 1
                    FOR UPDATE OF r SKIP LOCKED
                    """).ToListAsync(token);
                if (candidates.Count == 0)
                {
                    return null;
                }

                var task = await database.Tasks.SingleAsync(row => row.Id == candidates[0], token);
                // The choice was made before the lock. Meanwhile the worker of an ended lease may have renewed it or finished the task.
                if (task.Status != AuditTaskStatus.Pending && !(task.Status == AuditTaskStatus.Leased && task.LeaseExpiresAt <= now))
                {
                    continue;
                }

                var run = await database.Runs.SingleAsync(row => row.Id == task.RunId, token);
                if (run.CancelRequested || task.Attempts >= task.MaxAttempts)
                {
                    // The worker of the last attempt disappeared.
                    await SetAsync(
                        task with { Error = "The worker stopped during the last attempt." },
                        run.CancelRequested ? AuditTaskStatus.Cancelled : AuditTaskStatus.Failed, token);
                    await AdvanceAsync(run, null, token);
                    continue;
                }

                var claimed = task with
                {
                    Status = AuditTaskStatus.Leased,
                    Attempts = task.Attempts + 1,
                    Fencing = task.Fencing + 1,
                    LeaseOwner = worker,
                    LeaseExpiresAt = now + lease,
                    DeferReason = null,
                    Error = null,
                };
                database.Update(claimed);
                database.Add(new TaskAttempt { TaskId = task.Id, Fencing = claimed.Fencing, Worker = worker, StartedAt = now });
                await database.SaveAsync(token);
                if (run.Status != RunStatus.Running)
                {
                    run = run.Status == RunStatus.Deferred ? run.ChangeStatus(RunStatus.Queued, null, now) : run;
                    run = run.ChangeStatus(RunStatus.Running, null, now);
                    await SaveRunAsync(run, token);
                }

                return new ClaimedTask(claimed, run);
            }
        },
        ct);

    public Task<bool> FinishAsync(AuditTask task, TaskOutcome outcome, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            // Nothing of an attempt that could not be stored may come along.
            database.ChangeTracker.Clear();
            var run = await LockRunAsync(task.RunId, token);
            // A renewal does not lock the run, so the row of the task is locked too.
            var current = await database.Tasks.FromSql($"SELECT * FROM auditmesh.tasks WHERE id = {task.Id} FOR UPDATE").SingleAsync(token);
            // After an upgrade the result belongs to the old schema. Another process does the task again when the lease has ended.
            if (current.Status != AuditTaskStatus.Leased || current.Fencing != task.Fencing || !await database.IsCurrentAsync(token))
            {
                return false;
            }

            var now = time.GetUtcNow();
            string? gap = null;
            switch (outcome)
            {
                case TaskOutcome.Completed completed:
                    if (completed.Commit is not null)
                    {
                        await completed.Commit(token);
                    }

                    gap = completed.Gap;
                    await SetAsync(current with { Result = completed.Result }, AuditTaskStatus.Completed, token);
                    if (!run.CancelRequested)
                    {
                        await AddAsync(run.Id, completed.Next ?? [], token);
                    }

                    break;
                case TaskOutcome.Retry retry when current.Attempts < current.MaxAttempts:
                    await SetAsync(current with { AvailableAt = now + retry.Delay, Error = retry.Error }, AuditTaskStatus.Pending, token);
                    break;
                case TaskOutcome.Retry retry:
                    await SetAsync(current with { Error = retry.Error }, AuditTaskStatus.Failed, token);
                    break;
                case TaskOutcome.Failed failed:
                    await SetAsync(current with { Error = failed.Error }, AuditTaskStatus.Failed, token);
                    break;
                case TaskOutcome.Blocked blocked:
                    await SetAsync(current with { Error = blocked.Error }, AuditTaskStatus.Blocked, token);
                    break;
                case TaskOutcome.Deferred deferred:
                    await SetAsync(
                        current with
                        {
                            AvailableAt = deferred.Until,
                            DeferReason = deferred.Error,
                            Error = deferred.Error,
                            Attempts = current.Attempts - 1,
                        },
                        AuditTaskStatus.Pending, token);
                    break;
                default:
                    await SetAsync(current, AuditTaskStatus.Cancelled, token);
                    break;
            }

            await AdvanceAsync(run, gap, token);
            return true;
        },
        ct);

    public Task<AuditRun> CancelRunAsync(Guid runId, string actor, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            var run = await LockRunAsync(runId, token);
            if (run.Status.IsFinal() || run.CancelRequested)
            {
                return run;
            }

            run = run with { CancelRequested = true, CancelledBy = actor, Version = run.Version + 1 };
            await SaveRunAsync(run, token);
            return await AdvanceAsync(run, null, token);
        },
        ct);

    public Task<AuditRun> ResumeRunAsync(Guid runId, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            var run = await LockRunAsync(runId, token);
            if (run.Status is not (RunStatus.Blocked or RunStatus.Deferred))
            {
                return run;
            }

            await database.Tasks.Where(task => task.RunId == runId
                    && (task.Status == AuditTaskStatus.Blocked || (task.Status == AuditTaskStatus.Pending && task.DeferReason != null)))
                .ExecuteUpdateAsync(
                    set => set.SetProperty(static task => task.Status, AuditTaskStatus.Pending)
                        .SetProperty(static task => task.AvailableAt, time.GetUtcNow())
                        .SetProperty(static task => task.DeferReason, (string?)null)
                        .SetProperty(static task => task.Attempts, 0),
                    token);
            run = run.ChangeStatus(RunStatus.Queued, null, time.GetUtcNow());
            await SaveRunAsync(run, token);
            return run;
        },
        ct);

    public Task<AuditRun?> FinishRunAsync(Guid runId, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            var run = await LockRunAsync(runId, token);
            if (run.Status is not (RunStatus.Blocked or RunStatus.Deferred))
            {
                return run;
            }

            var tasks = database.Tasks.Where(task => task.RunId == runId);
            if (!await tasks.AnyAsync(static task => (task.Stage == RunStage.Analyze || task.Stage == RunStage.Verify) && task.Status == AuditTaskStatus.Completed, token))
            {
                return null;
            }

            // None of them is being worked on: otherwise the run would not be in this state.
            await tasks.Where(static task => (task.Stage == RunStage.Analyze || task.Stage == RunStage.Verify)
                    && (task.Status == AuditTaskStatus.Pending || task.Status == AuditTaskStatus.Blocked))
                .ExecuteUpdateAsync(
                    static set => set.SetProperty(static task => task.Status, AuditTaskStatus.Failed)
                        .SetProperty(static task => task.DeferReason, (string?)null)
                        .SetProperty(static task => task.Error, "Left out by request."),
                    token);
            run = run.ChangeStatus(RunStatus.Queued, null, time.GetUtcNow());
            await SaveRunAsync(run, token);
            return await AdvanceAsync(run, null, token);
        },
        ct);

    private Task<AuditRun> LockRunAsync(Guid id, CancellationToken ct) =>
        database.Runs.FromSql($"SELECT * FROM auditmesh.runs WHERE id = {id} FOR UPDATE").SingleAsync(ct);

    private async Task<AuditRun> AdvanceAsync(AuditRun run, string? gap, CancellationToken ct)
    {
        // Without input and result: hundreds of tasks can have large ones, and this happens after each of them.
        var tasks = await database.Tasks.Where(task => task.RunId == run.Id).Select(static task => new AuditTask
        {
            Id = task.Id,
            RunId = task.RunId,
            Stage = task.Stage,
            Key = task.Key,
            Input = string.Empty,
            Status = task.Status,
            AvailableAt = task.AvailableAt,
            DeferReason = task.DeferReason,
            Error = task.Error,
        }).ToListAsync(ct);
        var decision = RunProgress.Decide(run, tasks, gap, time.GetUtcNow());
        if (decision.CancelPending)
        {
            // None of them is being worked on, so there is no lease and no attempt to close.
            await database.Tasks.Where(task => task.RunId == run.Id && (task.Status == AuditTaskStatus.Pending || task.Status == AuditTaskStatus.Blocked))
                .ExecuteUpdateAsync(static set => set.SetProperty(static task => task.Status, AuditTaskStatus.Cancelled), ct);
        }

        await AddAsync(run.Id, decision.Next, ct);
        if (decision.Run != run)
        {
            await SaveRunAsync(decision.Run, ct);
        }

        return decision.Run;
    }

    /// <summary>The caller holds the lock of the row, so the version needs no check.</summary>
    private Task<int> SaveRunAsync(AuditRun run, CancellationToken ct) => database.Runs.Where(row => row.Id == run.Id).ExecuteUpdateAsync(
        set => set.SetProperty(static row => row.Status, run.Status)
            .SetProperty(static row => row.StatusReason, run.StatusReason)
            .SetProperty(static row => row.StartedAt, run.StartedAt)
            .SetProperty(static row => row.FinishedAt, run.FinishedAt)
            .SetProperty(static row => row.CancelRequested, run.CancelRequested)
            .SetProperty(static row => row.CancelledBy, run.CancelledBy)
            .SetProperty(static row => row.Version, run.Version),
        ct);

    /// <summary>Ends the lease and closes the attempt.</summary>
    private async Task SetAsync(AuditTask task, AuditTaskStatus status, CancellationToken ct)
    {
        database.Update(task with { Status = status, LeaseOwner = null, LeaseExpiresAt = null });
        await database.SaveAsync(ct);
        await database.Attempts.Where(row => row.TaskId == task.Id && row.Fencing == task.Fencing && row.FinishedAt == null).ExecuteUpdateAsync(
            set => set.SetProperty(static row => row.FinishedAt, time.GetUtcNow())
                .SetProperty(static row => row.Outcome, status)
                .SetProperty(static row => row.Error, task.Error),
            ct);
    }
}
