using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>What has to happen to a run after one of its tasks changed. A pure function: the store applies the answer.</summary>
public static class RunProgress
{
    /// <param name="Run">The run after the change.</param>
    /// <param name="Next">Tasks of the next stage.</param>
    /// <param name="CancelPending">Tasks that were not started have to be cancelled.</param>
    public sealed record Decision(AuditRun Run, IReadOnlyList<NewTask> Next, bool CancelPending = false);

    /// <param name="run">The run before the change.</param>
    /// <param name="tasks">All its tasks after the change.</param>
    /// <param name="gap">Why a finished run is not complete.</param>
    /// <param name="now">Current moment.</param>
    public static Decision Decide(AuditRun run, IReadOnlyCollection<AuditTask> tasks, string? gap, DateTimeOffset now)
    {
        if (run.Status.IsFinal() || tasks.Any(static task => task.Status == AuditTaskStatus.Leased))
        {
            return new Decision(run, []);
        }

        if (run.CancelRequested)
        {
            return new Decision(run.ChangeStatus(RunStatus.Cancelled, "Cancelled by request.", now), [], CancelPending: true);
        }

        var pending = tasks.Where(static task => task.Status == AuditTaskStatus.Pending).ToList();
        if (pending.Count > 0)
        {
            // An ordinary retry waits for seconds and is not shown as a state of the run.
            var deferred = pending.All(task => task.AvailableAt > now && task.DeferReason is not null);
            return new Decision(
                deferred && run.Status == RunStatus.Running
                    ? run.ChangeStatus(RunStatus.Deferred, pending.MinBy(static task => task.AvailableAt)!.DeferReason, now)
                    : run,
                []);
        }

        if (tasks.FirstOrDefault(static task => task.Status == AuditTaskStatus.Blocked) is { } blocked)
        {
            return new Decision(
                run.Status is RunStatus.Running or RunStatus.Queued ? run.ChangeStatus(RunStatus.Blocked, blocked.Error, now) : run, []);
        }

        // One failed unit leaves a gap. Without a snapshot, a plan or a reconciliation there is no result at all.
        var failed = tasks.Where(static task => task.Status == AuditTaskStatus.Failed).OrderBy(static task => task.Stage).ThenBy(static task => task.Key, StringComparer.Ordinal).ToList();
        if (failed.FirstOrDefault(static task => task.Stage is not (RunStage.Analyze or RunStage.Verify)) is { } fatal)
        {
            return new Decision(run.ChangeStatus(RunStatus.Failed, $"{fatal.Stage}: {fatal.Error}", now), []);
        }

        var next = tasks.Max(static task => task.Stage) switch
        {
            RunStage.Acquire => run.Repair is null ? RunStage.Plan : RunStage.Repair,
            RunStage.Plan or RunStage.Analyze or RunStage.Verify => RunStage.Reconcile,
            RunStage.Reconcile => RunStage.Report,
            _ => (RunStage?)null,
        };
        if (next is { } stage)
        {
            return new Decision(run, [new NewTask(stage)]);
        }

        string?[] parts = [gap, failed.Count > 0 ? $"{failed.Count} task(s) failed: {failed[0].Error}" : null];
        var reason = parts.Any(static part => part is not null) ? string.Join(' ', parts.Where(static part => part is not null)) : null;
        return new Decision(run.ChangeStatus(reason is null ? RunStatus.Succeeded : RunStatus.Partial, reason, now), []);
    }
}
