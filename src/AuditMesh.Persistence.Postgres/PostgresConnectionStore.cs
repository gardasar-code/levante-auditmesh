using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresConnectionStore(AuditMeshDbContext database) : IConnectionStore
{
    public async Task<IReadOnlyList<ConnectionState>> ListAsync(WorkspaceId workspace, CancellationToken ct) =>
        await database.Connections.Where(row => row.Workspace == workspace).ToListAsync(ct);

    public Task SaveAsync(ConnectionState state, CancellationToken ct)
    {
        if (state.Version > 1)
        {
            return database.UpdateVersionedAsync(state, state.Version, ct);
        }

        database.Add(state);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, ConnectionCalls>> CountCallsAsync(WorkspaceId workspace, DateTimeOffset since, CancellationToken ct)
    {
        var runs = database.Runs.Where(row => row.Workspace == workspace);
        var counts = await database.ContextCalls.Where(row => row.RequestedAt >= since && runs.Any(run => run.Id == row.RunId))
            .GroupBy(static row => new { row.Server, row.Status })
            .Select(static group => new { group.Key.Server, group.Key.Status, Count = group.Count(), Last = group.Max(static row => row.RequestedAt) }).ToListAsync(ct);
        return counts.GroupBy(static item => item.Server).ToDictionary(static group => group.Key, static group =>
        {
            var byStatus = group.ToDictionary(static item => item.Status, static item => item.Count);
            return new ConnectionCalls(
                byStatus.GetValueOrDefault(ContextStatus.Received), byStatus.GetValueOrDefault(ContextStatus.Denied), byStatus.GetValueOrDefault(ContextStatus.Unavailable),
                byStatus.GetValueOrDefault(ContextStatus.Skipped), group.Max(static item => item.Last));
        });
    }
}
