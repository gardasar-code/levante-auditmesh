using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresSystemReader(AuditMeshDbContext database, SchemaMigrator migrator) : ISystemReader
{
    public async Task<SchemaState> GetSchemaAsync(CancellationToken ct)
    {
        var applied = (await database.Database.GetAppliedMigrationsAsync(ct)).ToList();
        return new SchemaState(await migrator.FindProblemAsync(ct) is null, applied.LastOrDefault(), applied.Count);
    }

    public async Task<QueueState> GetQueueAsync(DateTimeOffset now, CancellationToken ct)
    {
        // Tasks of finished runs are not taken by anybody.
        var tasks = database.Tasks.Where(row => database.Runs.Any(run => run.Id == row.RunId && (run.Status == RunStatus.Queued || run.Status == RunStatus.Running || run.Status == RunStatus.Deferred)));
        var waiting = tasks.Where(row => row.Status == AuditTaskStatus.Pending && row.AvailableAt <= now);
        var leased = tasks.Where(static row => row.Status == AuditTaskStatus.Leased);
        return new QueueState(
            await waiting.CountAsync(ct),
            await tasks.CountAsync(row => row.Status == AuditTaskStatus.Pending && row.AvailableAt > now, ct),
            await leased.CountAsync(row => row.LeaseExpiresAt > now, ct),
            await leased.CountAsync(row => row.LeaseExpiresAt <= now, ct),
            await waiting.MinAsync(static row => (DateTimeOffset?)row.AvailableAt, ct),
            await database.Runs.CountAsync(static row => row.Status == RunStatus.Blocked, ct),
            await database.Runs.CountAsync(static row => row.Status == RunStatus.Deferred, ct));
    }

    /// <summary>The only place that reads a table of Quartz. It keeps the moments as ticks in UTC.</summary>
    public async Task<(int Triggers, DateTimeOffset? NextAt)> GetTriggersAsync(CancellationToken ct)
    {
        var next = await database.Database.SqlQuery<long>($"SELECT next_fire_time AS \"Value\" FROM quartz.qrtz_triggers WHERE next_fire_time IS NOT NULL").ToListAsync(ct);
        return (next.Count, next.Count == 0 ? null : new DateTimeOffset(next.Min(), TimeSpan.Zero));
    }

    public async Task<(int Count, long Bytes)> MeasureArtifactsAsync(CancellationToken ct) =>
        (await database.Artifacts.CountAsync(ct), await database.Artifacts.SumAsync(static row => row.Size, ct));

    public async Task<IReadOnlyList<TrailEntry>> ListTrailAsync(IReadOnlyCollection<WorkspaceId> workspaces, TrailFilter filter, PageRequest page, CancellationToken ct)
    {
        // Ids have no signs that mean something in a pattern.
        var names = workspaces.Select(static item => item.Value).ToList();
        var patterns = names.Select(static name => name + "/%").ToList();
        return await database.AuditLog
            .Where(row => EF.Functions.Like(row.Subject, ProviderCommands.SubjectPrefix + "%") || names.Contains(row.Subject) || patterns.Any(pattern => EF.Functions.Like(row.Subject, pattern)))
            .If(page.After is not null, row => row.Id < page.AfterNumber)
            .If(filter.Actor is not null, row => row.Actor.Contains(filter.Actor!))
            .If(filter.Command is not null, row => row.Command == filter.Command)
            .If(filter.Channel is not null, row => row.Channel == filter.Channel)
            .If(filter.Outcome is not null, row => row.Outcome == filter.Outcome)
            .OrderByDescending(static row => row.Id).Take(page.Limit + 1)
            .Select(static row => new TrailEntry(row.Id, row.At, row.Actor, row.Channel, row.Command, row.Subject, row.Outcome)).ToListAsync(ct);
    }
}
