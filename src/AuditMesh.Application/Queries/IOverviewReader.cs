using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>Counts in the database, with the same filters as <see cref="IAuditReader"/>. Null for the visible repositories means all.</summary>
public interface IOverviewReader
{
    Task<IReadOnlyList<RunCount>> CountRunsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, DateTimeOffset since, CancellationToken ct);

    Task<IReadOnlyList<FindingCount>> CountFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct);

    Task<int> CountFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter, CancellationToken ct);

    /// <summary>Open and returned findings. One finding counts for each of its repositories.</summary>
    Task<IReadOnlyDictionary<RepositoryId, int>> CountOpenFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct);

    Task<AuditRun?> FindLastCompleteAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct);

    /// <summary>The last finished audit of every repository.</summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="visible">Repositories the caller sees.</param>
    /// <param name="complete">Only audits that checked everything.</param>
    /// <param name="ct">Cancellation.</param>
    Task<IReadOnlyDictionary<RepositoryId, RepositoryAudit>> ListLastAuditsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, bool complete, CancellationToken ct);

    /// <summary>The newest audit of every repository when it was stopped or failed.</summary>
    Task<IReadOnlyDictionary<RepositoryId, WithoutResults>> ListWithoutResultsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct);

    /// <summary>The newest audit with results that had the repository together with others.</summary>
    Task<IReadOnlyDictionary<RepositoryId, Guid>> ListLastWithLinksAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct);

    Task<UsageTotals> SumUsageAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, DateTimeOffset since, CancellationToken ct);
}
