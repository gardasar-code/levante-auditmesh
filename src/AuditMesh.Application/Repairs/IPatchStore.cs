using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Repairs;

namespace Levante.AuditMesh.Application.Repairs;

public interface IPatchStore
{
    /// <summary>Decisions about the patches of one workspace go one after another until the end of the transaction.</summary>
    Task LockAsync(WorkspaceId workspace, CancellationToken ct);

    Task<Patch?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<Patch>> ListAsync(WorkspaceId workspace, Guid findingId, CancellationToken ct);

    /// <summary>Patches for the current version of their findings.</summary>
    Task<IReadOnlyList<Patch>> ListCurrentAsync(WorkspaceId workspace, CancellationToken ct);

    Task AddAsync(Patch patch, CancellationToken ct);

    /// <summary>The caller holds the lock of the workspace.</summary>
    Task UpdateAsync(Patch patch, CancellationToken ct);

    /// <summary>Saves the result of the run, unless there is one already.</summary>
    Task CompleteAsync(Patch patch, CancellationToken ct);

    /// <summary>Takes the next patch that has to be published or withdrawn. Not more than one at a time goes to one place.</summary>
    Task<Patch?> ClaimAsync(TimeSpan lease, CancellationToken ct);

    /// <returns>False: another worker has the patch. Nothing is written.</returns>
    Task<bool> FinishAsync(Patch patch, CancellationToken ct);
}
