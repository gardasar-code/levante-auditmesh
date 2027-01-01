using Levante.AuditMesh.Application.Workers;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

/// <summary>The one row that says which evidence files belong to this database.</summary>
public sealed record InstallationStorage(int Id, Guid Mark)
{
    public const int Only = 1;
}

internal sealed class PostgresWorkerStore(AuditMeshDbContext database) : IWorkerStore
{
    public async Task SaveAsync(WorkerProcess process, CancellationToken ct)
    {
        await database.Workers.Where(row => row.SeenAt < process.SeenAt.AddDays(-1)).ExecuteDeleteAsync(ct);
        if (await database.Workers.Where(row => row.Id == process.Id).ExecuteUpdateAsync(
            set => set.SetProperty(static row => row.SeenAt, process.SeenAt).SetProperty(static row => row.Problem, process.Problem).SetProperty(static row => row.Cache, process.Cache), ct) == 0)
        {
            database.Add(process);
            await database.SaveAsync(ct);
        }
    }

    public Task RemoveAsync(Guid id, CancellationToken ct) => database.Workers.Where(row => row.Id == id).ExecuteDeleteAsync(ct);

    public async Task<IReadOnlyList<WorkerProcess>> ListAsync(DateTimeOffset seenSince, CancellationToken ct) =>
        await database.Workers.Where(row => row.SeenAt >= seenSince).OrderBy(static row => row.Name).ThenBy(static row => row.Id).ToListAsync(ct);

    public Task<DateTimeOffset> ReadClockAsync(CancellationToken ct) =>
        database.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync(ct);

    public async Task<Guid> AgreeOnStorageAsync(Guid mark, CancellationToken ct)
    {
        await database.Database.ExecuteSqlAsync($"INSERT INTO auditmesh.storage (id, mark) VALUES ({InstallationStorage.Only}, {mark}) ON CONFLICT (id) DO NOTHING", ct);
        return (await database.Storage.SingleAsync(ct)).Mark;
    }

    public Task ReplaceStorageAsync(Guid mark, CancellationToken ct) => database.Database.ExecuteSqlAsync(
        $"INSERT INTO auditmesh.storage (id, mark) VALUES ({InstallationStorage.Only}, {mark}) ON CONFLICT (id) DO UPDATE SET mark = excluded.mark", ct);
}
