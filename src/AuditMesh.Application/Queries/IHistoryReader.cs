using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>A finished audit of source.</summary>
public sealed record PastAudit(DateTimeOffset FinishedAt, RunStatus Status, IReadOnlyList<RepositoryId> Repositories);

/// <summary>A finding with everything that happened to it, the oldest change first.</summary>
public sealed record FindingHistory(Finding Finding, IReadOnlyList<FindingEvent> Events)
{
    /// <summary>The state right after the given moment. Null: nobody knew the finding yet.</summary>
    public FindingStatus? StatusAt(DateTimeOffset moment) => Events.LastOrDefault(item => item.At <= moment)?.Status;

    public bool IsOpenAt(DateTimeOffset moment) => StatusAt(moment) is FindingStatus.Open or FindingStatus.Regressed;
}

/// <summary>What was true at an earlier moment. Rows of audits and findings are never deleted; only files expire.</summary>
public interface IHistoryReader
{
    /// <summary>Audits that finished then or later, without those of the links alone.</summary>
    Task<IReadOnlyList<PastAudit>> ListAuditsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, DateTimeOffset since, CancellationToken ct);

    /// <summary>When every repository was checked completely for the first time.</summary>
    Task<IReadOnlyDictionary<RepositoryId, DateTimeOffset>> ListFirstCompleteAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct);

    /// <summary>Findings all of whose repositories are among the given ones.</summary>
    Task<IReadOnlyList<FindingHistory>> ListFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId> repositories, CancellationToken ct);

    /// <summary>Units of an audit, only those of the given repositories.</summary>
    Task<UnitCounts> CountUnitsAsync(Guid runId, IReadOnlyCollection<RepositoryId> repositories, CancellationToken ct);

    /// <summary>Whether the audit came as far as its links. Without that an empty graph says nothing.</summary>
    Task<bool> HasGraphAsync(Guid runId, CancellationToken ct);
}
