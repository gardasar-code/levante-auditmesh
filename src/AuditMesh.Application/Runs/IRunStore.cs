using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

public interface IRunStore
{
    /// <summary>Returns the existing run when the trigger key is already used in the workspace.</summary>
    Task<(AuditRun Run, bool Created)> AddAsync(AuditRun run, CancellationToken ct);

    Task<AuditRun?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>Saves a changed copy. Throws <see cref="Commands.VersionConflictException"/> when somebody was faster.</summary>
    Task UpdateAsync(AuditRun run, CancellationToken ct);
}
