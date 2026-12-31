using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresRunStore(AuditMeshDbContext database) : IRunStore
{
    public Task<(AuditRun Run, bool Created)> AddAsync(AuditRun run, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            // Without the lock a parallel duplicate would break the transaction of the caller on the unique index.
            await database.LockAsync($"run/{run.Workspace}/{run.TriggerKey}", token);
            var existing = await database.Runs.FirstOrDefaultAsync(
                row => row.Workspace == run.Workspace && row.TriggerKey == run.TriggerKey, token);
            if (existing is not null)
            {
                return (existing, false);
            }

            database.Add(run);
            await database.SaveAsync(token);
            return (run, true);
        },
        ct);

    public Task<AuditRun?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) =>
        database.Runs.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public Task UpdateAsync(AuditRun run, CancellationToken ct) => database.UpdateVersionedAsync(run, run.Version, ct);
}
