namespace Levante.AuditMesh.Domain.Runs;

/// <summary>Stages of a run in the order of execution.</summary>
public enum RunStage
{
    Acquire = 1,
    Plan = 2,
    Analyze = 3,
    Verify = 4,
    Reconcile = 5,
    Report = 6,

    /// <summary>Writes and tests a repair. It follows the first stage and is the last one.</summary>
    Repair = 7,
}

public enum AuditTaskStatus
{
    /// <summary>Waits for a worker, not earlier than <see cref="AuditTask.AvailableAt"/>.</summary>
    Pending,
    Leased,
    Completed,
    Failed,
    Blocked,
    Cancelled,
}

/// <summary>A unit of work in the queue. It can be executed more than once, so its effect has to be idempotent.</summary>
public sealed record AuditTask
{
    public required Guid Id { get; init; }

    public required Guid RunId { get; init; }

    public required RunStage Stage { get; init; }

    /// <summary>Unique within the run and the stage.</summary>
    public required string Key { get; init; }

    public string Input { get; init; } = "{}";

    /// <summary>Order among the tasks that were added together: the more important ones first, in case the budget does not suffice.</summary>
    public int Position { get; init; }

    public AuditTaskStatus Status { get; init; } = AuditTaskStatus.Pending;

    public int Attempts { get; init; }

    public int MaxAttempts { get; init; } = 3;

    public required DateTimeOffset AvailableAt { get; init; }

    /// <summary>Why the task waits for <see cref="AvailableAt"/>, for example a quota. Null for an ordinary retry.</summary>
    public string? DeferReason { get; init; }

    public string? LeaseOwner { get; init; }

    public DateTimeOffset? LeaseExpiresAt { get; init; }

    /// <summary>Grows with every claim. A worker with an older number has lost the task.</summary>
    public long Fencing { get; init; }

    public string? Result { get; init; }

    public string? Error { get; init; }
}

/// <summary>One execution of a task, kept for the history.</summary>
public sealed record TaskAttempt
{
    public required Guid TaskId { get; init; }

    public required long Fencing { get; init; }

    public required string Worker { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>Null while it runs or when the worker disappeared.</summary>
    public AuditTaskStatus? Outcome { get; init; }

    public string? Error { get; init; }
}
