using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;

namespace Levante.AuditMesh.Application.Runs;

/// <param name="Stage">Stage the task belongs to.</param>
/// <param name="Key">Unique within the stage. Adding the same task again does nothing.</param>
/// <param name="Input">JSON for the handler.</param>
public sealed record NewTask(RunStage Stage, string Key = NewTask.Whole, string Input = "{}")
{
    /// <summary>The stage has one task for the whole run.</summary>
    public const string Whole = "all";
}

public sealed record ClaimedTask(AuditTask Task, AuditRun Run);

public enum LeaseState
{
    Held,

    /// <summary>Another worker has the task. The result must be thrown away.</summary>
    Lost,

    /// <summary>The run is being cancelled.</summary>
    CancelRequested,
}

/// <summary>How an execution ended.</summary>
public abstract record TaskOutcome
{
    /// <param name="Result">JSON, kept with the task.</param>
    /// <param name="Next">Tasks found by this one.</param>
    /// <param name="Gap">Why the run cannot be called complete.</param>
    /// <param name="Commit">Writes the data of the task in the transaction that completes it.</param>
    public sealed record Completed(
        string Result = "{}", IReadOnlyList<NewTask>? Next = null, string? Gap = null, Func<CancellationToken, Task>? Commit = null) : TaskOutcome;

    /// <summary>Tried again after a pause until the attempts are used up.</summary>
    public sealed record Retry(string Error, TimeSpan Delay) : TaskOutcome;

    /// <param name="Error">Why there is no result.</param>
    /// <param name="OverBudget">Nothing was wrong with the task, it was only not affordable in this run.</param>
    public sealed record Failed(string Error, bool OverBudget = false) : TaskOutcome;

    /// <summary>Needs an operator.</summary>
    public sealed record Blocked(string Error) : TaskOutcome;

    /// <summary>Continues by itself at a known moment. It does not use up an attempt.</summary>
    public sealed record Deferred(string Error, DateTimeOffset Until) : TaskOutcome;

    public sealed record Cancelled : TaskOutcome;
}

/// <summary>The durable queue (ADR-004). A task is executed at least once.</summary>
public interface ITaskQueue
{
    Task AddAsync(Guid runId, IReadOnlyList<NewTask> tasks, CancellationToken ct);

    /// <summary>
    /// Takes the next task. Runs of one workspace that share a repository do not run together, and the limits hold for all processes
    /// together. Nothing is taken while the schema is not the one of this version.
    /// </summary>
    Task<ClaimedTask?> ClaimAsync(string worker, TimeSpan lease, ClaimLimits limits, CancellationToken ct);

    /// <summary>Returns false when the task was lost in the meantime. Nothing is written then.</summary>
    Task<bool> FinishAsync(AuditTask task, TaskOutcome outcome, CancellationToken ct);

    /// <param name="runId">A run that has ended or is being stopped stays as it is.</param>
    /// <param name="actor">Who asks for it.</param>
    /// <param name="ct">Cancellation.</param>
    Task<AuditRun> CancelRunAsync(Guid runId, string actor, CancellationToken ct);

    Task<AuditRun> ResumeRunAsync(Guid runId, CancellationToken ct);

    /// <summary>Gives up the questions to agents that are still open, so a blocked or deferred run ends with the answers it has.</summary>
    /// <returns>Null when no agent has answered yet: then there is nothing to end with.</returns>
    Task<AuditRun?> FinishRunAsync(Guid runId, CancellationToken ct);
}

public interface IScheduleStore
{
    Task<Schedule?> FindAsync(WorkspaceId workspace, string id, CancellationToken ct);

    Task<IReadOnlyList<Schedule>> ListAsync(CancellationToken ct);

    Task AddAsync(Schedule schedule, CancellationToken ct);

    Task UpdateAsync(Schedule schedule, CancellationToken ct);

    /// <summary>Remembers moments without an audit. Not a change of the schedule, so its version stays. An older or the same moment changes nothing.</summary>
    Task MarkMissedAsync(WorkspaceId workspace, string id, DateTimeOffset last, int count, MissedReason reason, CancellationToken ct);

    Task RemoveAsync(Schedule schedule, CancellationToken ct);
}
