using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

/// <param name="Status">Null: all.</param>
/// <param name="Repository">One of the repositories of the run.</param>
/// <param name="Since">Created then or later.</param>
public sealed record RunFilter(RunStatus? Status = null, RepositoryId? Repository = null, DateTimeOffset? Since = null);

/// <param name="Statuses">Null or empty: all.</param>
/// <param name="Severities">Null or empty: all.</param>
/// <param name="Repository">One of the repositories of the finding.</param>
/// <param name="Rule">The exact rule.</param>
/// <param name="Text">A part of the title or of the rule, in any case.</param>
/// <param name="Sort">Order of the list.</param>
/// <param name="NewSince">Seen for the first time then or later.</param>
/// <param name="ChangedSince">In its current state since then or later.</param>
/// <param name="Run">Confirmed by this run.</param>
/// <param name="Decided">Whether the current state is the word of a person.</param>
/// <param name="EndsBefore">An accepted risk or a suppression ends before then.</param>
/// <param name="RepairWaitingAt">A repair could be allowed at this moment.</param>
public sealed record FindingFilter(
    IReadOnlyList<FindingStatus>? Statuses = null, IReadOnlyList<Severity>? Severities = null, RepositoryId? Repository = null, string? Rule = null,
    string? Text = null, FindingSort Sort = FindingSort.Newest, DateTimeOffset? NewSince = null, DateTimeOffset? ChangedSince = null, Guid? Run = null, bool? Decided = null,
    DateTimeOffset? EndsBefore = null, DateTimeOffset? RepairWaitingAt = null)
{
    public const int MaxText = 100;
}

public enum FindingSort
{
    Newest,

    /// <summary>The most severe first, then the newest.</summary>
    Severity,
}

/// <param name="Finding">The current state.</param>
/// <param name="Event">What the run changed. Null: it was only seen again.</param>
public sealed record RunFinding(Finding Finding, FindingEvent? Event);

/// <summary>
/// Lists for people. Every list is limited by the caller and asks for <see cref="PageRequest.Limit"/> + 1 rows. The visible repositories
/// are a part of the query, so a page is never shorter because something was hidden. Null means all.
/// </summary>
public interface IAuditReader
{
    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<AuditRun>> ListRunsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, RunFilter filter, PageRequest page, CancellationToken ct);

    /// <summary>What the runs checked and found. A run that planned nothing yet is not in the answer.</summary>
    Task<IReadOnlyDictionary<Guid, RunResults>> CountResultsAsync(IReadOnlyCollection<Guid> runs, CancellationToken ct);

    Task<IReadOnlyList<Finding>> ListFindingsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter, PageRequest page, CancellationToken ct);

    Task<IReadOnlyList<AuditTask>> ListTasksAsync(Guid runId, AuditTaskStatus? status, PageRequest page, CancellationToken ct);

    /// <summary>Number of tasks by stage and status, with the earliest moment one of them can start.</summary>
    Task<IReadOnlyList<(RunStage Stage, AuditTaskStatus Status, int Count, DateTimeOffset AvailableAt)>> CountTasksAsync(Guid runId, CancellationToken ct);

    /// <summary>A running audit that has one of the repositories of this one.</summary>
    Task<AuditRun?> FindRunBeforeAsync(AuditRun run, CancellationToken ct);

    /// <summary>The newest first. A wait of a task is an attempt too.</summary>
    Task<IReadOnlyList<TaskAttempt>> ListAttemptsAsync(Guid runId, Guid taskId, PageRequest page, CancellationToken ct);

    /// <param name="runId">The run.</param>
    /// <param name="status">Only units in this state.</param>
    /// <param name="file">Only units with a file whose path contains this text, in any case.</param>
    /// <param name="page">The page.</param>
    /// <param name="ct">Cancellation.</param>
    Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, UnitStatus? status, string? file, PageRequest page, CancellationToken ct);

    /// <summary>Number of units by point of view, in the order of the names.</summary>
    Task<IReadOnlyList<ProfileCoverage>> CountUnitsAsync(Guid runId, CancellationToken ct);

    /// <summary>The last visible audit that checked these contents.</summary>
    Task<IReadOnlyDictionary<(RepositoryId Repository, string ContentHash), CheckedByView>> ListCheckedByAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, IReadOnlyCollection<string> hashes, CancellationToken ct);

    /// <summary>Number of units without a result whose same content another audit checked.</summary>
    Task<int> CountElsewhereAsync(AuditRun run, CancellationToken ct);

    /// <summary>Units without a result by reason, the most frequent first.</summary>
    Task<IReadOnlyList<OpenUnitsView>> ListOpenUnitsAsync(Guid runId, CancellationToken ct);

    /// <summary>Statements of the agents, in the order they were made.</summary>
    Task<IReadOnlyList<Candidate>> ListCandidatesAsync(Guid runId, CandidateStatus? status, PageRequest page, CancellationToken ct);

    Task<Candidate?> FindCandidateAsync(Guid runId, Guid id, CancellationToken ct);

    Task<IReadOnlyDictionary<CandidateStatus, int>> CountCandidatesAsync(Guid runId, CancellationToken ct);

    /// <summary>What the budget of the run counts.</summary>
    Task<(int Calls, long Tokens)> CountExecutionsAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(Guid runId, CancellationToken ct);

    /// <summary>Findings the run confirmed or changed.</summary>
    Task<IReadOnlyList<RunFinding>> ListRunFindingsAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyList<RunReportFile>> ListReportsAsync(Guid runId, CancellationToken ct);

    /// <summary>The same reports with what became of their files.</summary>
    Task<IReadOnlyList<ReportView>> ListReportStatesAsync(AuditRun run, CancellationToken ct);

    Task<AgentExecution?> FindExecutionAsync(Guid runId, Guid id, CancellationToken ct);

    /// <summary>The oldest first.</summary>
    /// <param name="runId">The audit.</param>
    /// <param name="failed">Only calls without a usable answer.</param>
    /// <param name="page">The page.</param>
    /// <param name="ct">Cancellation.</param>
    Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(Guid runId, bool failed, PageRequest page, CancellationToken ct);

    Task AddReportsAsync(IReadOnlyList<RunReportFile> reports, CancellationToken ct);

    /// <summary>The last run of every schedule.</summary>
    Task<IReadOnlyDictionary<string, AuditRun>> ListLastScheduledAsync(WorkspaceId workspace, CancellationToken ct);

    /// <summary>The schedules with moments after <paramref name="since"/> that got no audit.</summary>
    Task<IReadOnlyDictionary<string, MissedView>> ListMissedAsync(WorkspaceId workspace, DateTimeOffset since, CancellationToken ct);

    Task<IReadOnlyDictionary<string, ProviderDay>> SumProvidersAsync(DateTimeOffset since, CancellationToken ct);
}
