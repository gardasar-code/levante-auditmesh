using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

public sealed record RunFilter(RunStatus? Status = null, RepositoryId? Repository = null);

public sealed record FindingFilter(
    IReadOnlyList<FindingStatus>? Statuses = null, IReadOnlyList<Severity>? Severities = null, RepositoryId? Repository = null, string? Rule = null);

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

    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<Finding>> ListFindingsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter, PageRequest page, CancellationToken ct);

    Task<IReadOnlyList<AuditTask>> ListTasksAsync(Guid runId, AuditTaskStatus? status, PageRequest page, CancellationToken ct);

    Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, UnitStatus? status, PageRequest page, CancellationToken ct);

    Task<IReadOnlyDictionary<UnitStatus, int>> CountUnitsAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyDictionary<CandidateStatus, int>> CountCandidatesAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(Guid runId, CancellationToken ct);

    /// <summary>Findings the run confirmed or changed.</summary>
    Task<IReadOnlyList<RunFinding>> ListRunFindingsAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyList<RunReportFile>> ListReportsAsync(Guid runId, CancellationToken ct);

    Task AddReportsAsync(IReadOnlyList<RunReportFile> reports, CancellationToken ct);
}
