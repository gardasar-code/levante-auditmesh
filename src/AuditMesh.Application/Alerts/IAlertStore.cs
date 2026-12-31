using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Alerts;

namespace Levante.AuditMesh.Application.Alerts;

public interface IAlertStore
{
    Task AddAsync(IReadOnlyList<AlertImport> results, CancellationToken ct);

    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<AlertImport>> ListAsync(WorkspaceId workspace, IReadOnlySet<RepositoryId>? visible, PageRequest page, CancellationToken ct);

    /// <summary>Accepted ones of one tool: those of the commit first, then the newest.</summary>
    Task<IReadOnlyList<AlertImport>> ListForAsync(WorkspaceId workspace, RepositoryId repository, string source, string tool, CommitSha commit, int limit, CancellationToken ct);

    Task AddUsesAsync(IReadOnlyList<AlertUse> uses, CancellationToken ct);

    Task UpdateUsesAsync(IReadOnlyList<AlertUse> uses, CancellationToken ct);

    Task<IReadOnlyList<AlertUse>> ListUsesAsync(Guid runId, CancellationToken ct);
}
