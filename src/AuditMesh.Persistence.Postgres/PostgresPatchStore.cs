using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Repairs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresPatchStore(AuditMeshDbContext database, TimeProvider time) : IPatchStore
{
    public Task LockAsync(WorkspaceId workspace, CancellationToken ct) => database.LockAsync(LockOf(workspace), ct);

    public Task<Patch?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) => database.Patches.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public async Task<IReadOnlyList<Patch>> ListAsync(WorkspaceId workspace, Guid findingId, CancellationToken ct) =>
        await database.Patches.Where(row => row.Workspace == workspace && row.FindingId == findingId).OrderByDescending(static row => row.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<Patch>> ListCurrentAsync(WorkspaceId workspace, CancellationToken ct) => await database.Patches
        .Where(row => row.Workspace == workspace && database.Findings.Any(finding => finding.Id == row.FindingId && finding.Version == row.FindingVersion)).ToListAsync(ct);

    public Task AddAsync(Patch patch, CancellationToken ct)
    {
        database.Add(patch);
        return database.SaveAsync(ct);
    }

    public Task UpdateAsync(Patch patch, CancellationToken ct)
    {
        database.Update(patch);
        return database.SaveAsync(ct);
    }

    public Task CompleteAsync(Patch patch, CancellationToken ct) => database.Patches.Where(row => row.Id == patch.Id && row.Status == PatchStatus.Requested).ExecuteUpdateAsync(
        set => set.SetProperty(static row => row.Status, patch.Status).SetProperty(static row => row.Check, patch.Check).SetProperty(static row => row.Reason, patch.Reason)
            .SetProperty(static row => row.ContentHash, patch.ContentHash),
        ct);

    public Task<Patch?> ClaimAsync(TimeSpan lease, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync("patches/claim", token);
            if (!await database.IsCurrentAsync(token))
            {
                return null;
            }

            var now = time.GetUtcNow();
            var waiting = database.Patches.Where(static row => row.Status == PatchStatus.Approved || row.Status == PatchStatus.Withdrawing);
            var found = await waiting.Where(row => row.AvailableAt <= now && (row.LeaseExpiresAt == null || row.LeaseExpiresAt <= now))
                .Where(row => !waiting.Any(other => other.Destination == row.Destination && other.LeaseExpiresAt > now))
                .OrderBy(static row => row.AvailableAt).ThenBy(static row => row.Id).FirstOrDefaultAsync(token);
            if (found is null)
            {
                return null;
            }

            // A person can withdraw the patch until this moment.
            await database.LockAsync(LockOf(found.Workspace), token);
            found = await database.Patches.SingleAsync(row => row.Id == found.Id, token);
            if (found.Status is not (PatchStatus.Approved or PatchStatus.Withdrawing))
            {
                return null;
            }

            var claimed = found with { Attempts = found.Attempts + 1, Fencing = found.Fencing + 1, LeaseExpiresAt = now + lease };
            database.Update(claimed);
            await database.SaveAsync(token);
            return claimed;
        },
        ct);

    public Task<bool> FinishAsync(Patch patch, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync(LockOf(patch.Workspace), token);
            var held = await database.Patches.SingleAsync(row => row.Id == patch.Id, token);
            if (held.LeaseExpiresAt is null || held.Fencing != patch.Fencing || !await database.IsCurrentAsync(token))
            {
                return false;
            }

            database.Update(patch);
            await database.SaveAsync(token);
            return true;
        },
        ct);

    private static string LockOf(WorkspaceId workspace) => $"patches/{workspace}";
}
