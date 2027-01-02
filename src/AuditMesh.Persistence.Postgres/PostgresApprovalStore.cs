using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresApprovalStore(AuditMeshDbContext database, TimeProvider time) : IApprovalStore
{
    public Task<ApprovalRequest?> FindAsync(CommandKey key, CancellationToken ct) => database.Approvals.FirstOrDefaultAsync(
        row => row.Requester == key.Actor && row.Command == key.Command && row.IdempotencyKey == key.IdempotencyKey, ct);

    public Task<ApprovalRequest?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) =>
        database.Approvals.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public async Task<IReadOnlyList<ApprovalRequest>> ListAsync(WorkspaceId workspace, bool waitingOnly, PageRequest page, CancellationToken ct)
    {
        var after = page.AfterId;
        var now = time.GetUtcNow();
        return await database.Approvals.Where(row => row.Workspace == workspace)
            .If(waitingOnly, row => row.Status == ApprovalStatus.Waiting && row.ExpiresAt > now)
            .If(after is not null, row => row.Id < after)
            .OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
    }

    public Task<int> CountWaitingAsync(string requester, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return database.Approvals.CountAsync(row => row.Requester == requester && row.Status == ApprovalStatus.Waiting && row.ExpiresAt > now, ct);
    }

    public Task AddAsync(ApprovalRequest request, CancellationToken ct)
    {
        database.Add(request);
        return database.SaveAsync(ct);
    }

    public async Task<bool> ChangeAsync(ApprovalRequest changed, ApprovalStatus expected, CancellationToken ct) =>
        await database.Approvals.Where(row => row.Id == changed.Id && row.Status == expected).ExecuteUpdateAsync(
            update => update.SetProperty(static row => row.Status, changed.Status).SetProperty(static row => row.ExpiresAt, changed.ExpiresAt)
                .SetProperty(static row => row.DecidedBy, changed.DecidedBy).SetProperty(static row => row.DecidedAt, changed.DecidedAt)
                .SetProperty(static row => row.Reference, changed.Reference).SetProperty(static row => row.Reason, changed.Reason),
            ct) == 1;
}
