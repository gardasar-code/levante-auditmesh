using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresRunStore(AuditMeshDbContext database) : IRunStore
{
    private static readonly RunStatus[] Final = [.. Enum.GetValues<RunStatus>().Where(static status => status.IsFinal())];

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

    public Task<AuditRun?> FindByKeyAsync(WorkspaceId workspace, string triggerKey, CancellationToken ct) =>
        database.Runs.FirstOrDefaultAsync(row => row.Workspace == workspace && row.TriggerKey == triggerKey, ct);

    public async Task<IReadOnlyList<Guid>> ListActiveAsync(WorkspaceId workspace, string requestedBy, string pinnedRef, CancellationToken ct) =>
        await database.Runs.Where(row => row.Workspace == workspace && row.RequestedBy == requestedBy && row.PinnedRef == pinnedRef && !Final.Contains(row.Status))
            .Select(static row => row.Id).ToListAsync(ct);

    public Task<int> CountWaitingAsync(WorkspaceId workspace, CancellationToken ct) =>
        database.Runs.CountAsync(row => row.Workspace == workspace && row.Status == RunStatus.Queued, ct);

    public Task<int> CountRequestedAsync(WorkspaceId workspace, string requestedBy, DateTimeOffset since, CancellationToken ct) =>
        database.Runs.CountAsync(row => row.Workspace == workspace && row.RequestedBy == requestedBy && row.CreatedAt >= since, ct);

    public Task<AuditRun?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) =>
        database.Runs.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public Task UpdateAsync(AuditRun run, CancellationToken ct) => database.UpdateVersionedAsync(run, run.Version, ct);

    public Task AddSnapshotsAsync(IReadOnlyList<RunSnapshot> snapshots, CancellationToken ct)
    {
        database.AddRange(snapshots);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<RunSnapshot>> ListSnapshotsAsync(Guid runId, CancellationToken ct) =>
        await database.Snapshots.Where(row => row.RunId == runId).OrderBy(static row => row.Repository).ToListAsync(ct);

    public async Task<CommitSha?> FindLastCommitAsync(WorkspaceId workspace, RepositoryId repository, string branch, CancellationToken ct) =>
        (await database.Runs
            .Where(run => run.Workspace == workspace && run.Repair == null && (run.Status == RunStatus.Succeeded || run.Status == RunStatus.Partial))
            .Join(
                database.Snapshots.Where(row => row.Repository == repository && row.Ref == branch),
                static run => run.Id,
                static row => row.RunId,
                static (run, row) => new { run.CreatedAt, Snapshot = row })
            .OrderByDescending(static item => item.CreatedAt)
            .Select(static item => item.Snapshot)
            .FirstOrDefaultAsync(ct))?.Commit;
}
