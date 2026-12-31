using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

public interface IRunStore
{
    /// <summary>Returns the existing run when the trigger key is already used in the workspace.</summary>
    Task<(AuditRun Run, bool Created)> AddAsync(AuditRun run, CancellationToken ct);

    Task<AuditRun?> FindByKeyAsync(WorkspaceId workspace, string triggerKey, CancellationToken ct);

    /// <summary>Runs of a caller that have not ended and look at the same git reference.</summary>
    Task<IReadOnlyList<Guid>> ListActiveAsync(WorkspaceId workspace, string requestedBy, string pinnedRef, CancellationToken ct);

    /// <summary>Runs that nobody has begun yet.</summary>
    Task<int> CountWaitingAsync(WorkspaceId workspace, CancellationToken ct);

    Task<int> CountRequestedAsync(WorkspaceId workspace, string requestedBy, DateTimeOffset since, CancellationToken ct);

    Task<AuditRun?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>Saves a changed copy. Throws <see cref="Commands.VersionConflictException"/> when somebody was faster.</summary>
    Task UpdateAsync(AuditRun run, CancellationToken ct);

    Task AddSnapshotsAsync(IReadOnlyList<RunSnapshot> snapshots, CancellationToken ct);

    Task<IReadOnlyList<RunSnapshot>> ListSnapshotsAsync(Guid runId, CancellationToken ct);

    /// <summary>The commit of the last finished run for this repository and branch.</summary>
    Task<CommitSha?> FindLastCommitAsync(WorkspaceId workspace, RepositoryId repository, string branch, CancellationToken ct);
}
