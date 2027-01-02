namespace Levante.AuditMesh.Domain.Runs;

public enum RunMode
{
    /// <summary>Everything in the scope, within the budget.</summary>
    Full,

    /// <summary>What changed since the previous checked commit.</summary>
    Incremental,

    /// <summary>Contracts between the repositories of the scope.</summary>
    CrossRepository,
}

public enum RunTrigger
{
    Manual,
    Schedule,

    /// <summary>A git server reported a new commit.</summary>
    Webhook,
}

/// <summary>One audit of a fixed set of repositories.</summary>
public sealed record AuditRun
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    public required RunMode Mode { get; init; }

    public required RunTrigger Trigger { get; init; }

    /// <summary>Unique within the workspace: the same request or the same planned moment gives one run.</summary>
    public required string TriggerKey { get; init; }

    public string? ScheduleId { get; init; }

    /// <summary>The commit somebody asked for. Null: the head of the branch at the start.</summary>
    public CommitSha? PinnedCommit { get; init; }

    /// <summary>The full name of the git reference the commit was reported for.</summary>
    public string? PinnedRef { get; init; }

    /// <summary>
    /// Number of the pull or merge request. Such a run looks only at the change and leaves the findings of the branch alone: the code is
    /// not a part of it yet.
    /// </summary>
    public int? Proposal { get; init; }

    /// <summary>Id of a patch. Such a run audits nothing: it only writes and tests this repair.</summary>
    public Guid? Repair { get; init; }

    public required string RequestedBy { get; init; }

    /// <summary>The settings as they were at the moment of the request. Later changes do not affect the run.</summary>
    public required string Configuration { get; init; }

    public required string ConfigurationHash { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public RunStatus Status { get; init; } = RunStatus.Queued;

    /// <summary>Why the run waits, failed or is not complete.</summary>
    public string? StatusReason { get; init; }

    /// <summary>The workers stop at the next checkpoint.</summary>
    public bool CancelRequested { get; init; }

    /// <summary>Who asked to stop it. Null also for runs that were stopped before this was recorded.</summary>
    public string? CancelledBy { get; init; }

    /// <summary>The first span of the run as a W3C traceparent. Null when nobody recorded it.</summary>
    public string? TraceParent { get; init; }

    public long Version { get; init; } = 1;

    public AuditRun ChangeStatus(RunStatus status, string? reason, DateTimeOffset now) => Status.CanChangeTo(status)
        ? this with
        {
            Status = status,
            StatusReason = reason,
            StartedAt = StartedAt ?? (status == RunStatus.Running ? now : null),
            FinishedAt = status.IsFinal() ? now : null,
            Version = Version + 1,
        }
        : throw new InvalidOperationException($"A run cannot change from {Status} to {status}.");
}

/// <summary>The commit a run looks at in one repository. It never changes.</summary>
public sealed record RunSnapshot
{
    public required Guid RunId { get; init; }

    public required RepositoryId Repository { get; init; }

    public required string Ref { get; init; }

    public required CommitSha Commit { get; init; }

    /// <summary>Git id of the root tree.</summary>
    public required CommitSha Tree { get; init; }

    /// <summary>The commit an incremental run is compared with.</summary>
    public CommitSha? Baseline { get; init; }

    /// <summary>Why everything is checked although an incremental run was asked for.</summary>
    public string? FullReason { get; init; }
}
