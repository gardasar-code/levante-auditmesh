using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Commands;

public interface IApprovalStore
{
    Task<ApprovalRequest?> FindAsync(CommandKey key, CancellationToken ct);

    Task<ApprovalRequest?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<ApprovalRequest>> ListAsync(WorkspaceId workspace, bool waitingOnly, PageRequest page, CancellationToken ct);

    Task<int> CountWaitingAsync(string requester, CancellationToken ct);

    Task AddAsync(ApprovalRequest request, CancellationToken ct);

    /// <summary>Saves the new state if the stored one is still the expected one.</summary>
    /// <returns>False: somebody was faster. Nothing is written.</returns>
    Task<bool> ChangeAsync(ApprovalRequest changed, ApprovalStatus expected, CancellationToken ct);
}
