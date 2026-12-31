using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresScheduleStore(AuditMeshDbContext database) : IScheduleStore
{
    public Task<Schedule?> FindAsync(WorkspaceId workspace, string id, CancellationToken ct) =>
        database.Schedules.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public async Task<IReadOnlyList<Schedule>> ListAsync(CancellationToken ct) => await database.Schedules.ToListAsync(ct);

    public Task AddAsync(Schedule schedule, CancellationToken ct)
    {
        database.Add(schedule);
        return database.SaveAsync(ct);
    }

    public Task RemoveAsync(Schedule schedule, CancellationToken ct)
    {
        database.Remove(schedule);
        return database.SaveAsync(ct);
    }

    public Task UpdateAsync(Schedule schedule, CancellationToken ct) => database.UpdateVersionedAsync(schedule, schedule.Version, ct);
}
