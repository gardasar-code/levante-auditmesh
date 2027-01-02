using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresSystemReader(AuditMeshDbContext database, SchemaMigrator migrator) : ISystemReader, IAlertHistory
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
        (await database.Artifacts.CountAsync(static row => row.RemovedAt == null, ct), await database.Artifacts.Where(static row => row.RemovedAt == null).SumAsync(static row => row.Size, ct));

    public async Task<IReadOnlyList<AlertPeriod>> ListAlertsAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
        await database.AlertPeriods.Where(row => row.EndedAt == null || row.EndedAt >= since).OrderByDescending(static row => row.BeganAt).ThenBy(static row => row.Alert).Take(limit).ToListAsync(ct);

    public async Task RecordAsync(IReadOnlyCollection<SystemAlert> alerts, DateTimeOffset now, DateTimeOffset keepFrom, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await database.LockAsync("alerts", ct);
        await database.AlertPeriods.Where(row => row.EndedAt < keepFrom).ExecuteDeleteAsync(ct);
        await database.AlertPeriods.Where(row => row.EndedAt == null && !alerts.Contains(row.Alert)).ExecuteUpdateAsync(set => set.SetProperty(static row => row.EndedAt, now), ct);
        var open = await database.AlertPeriods.Where(static row => row.EndedAt == null).Select(static row => row.Alert).ToListAsync(ct);
        database.AddRange(alerts.Except(open).Select(alert => new AlertPeriod { Alert = alert, BeganAt = now }));
        await database.SaveAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<DependencyState> GetDependenciesAsync(DateTimeOffset since, CancellationToken ct) => new(
        await database.ProviderStates.CountAsync(static row => row.Reason != null, ct),
        // Skipped and denied questions never reached the server.
        await database.ContextCalls.Where(row => row.RequestedAt >= since && (row.Status == ContextStatus.Received || row.Status == ContextStatus.Unavailable))
            .Join(database.Runs, static row => row.RunId, static run => run.Id, static (row, run) => new { run.Workspace, row.Server, row.Status })
            .GroupBy(static row => new { row.Workspace, row.Server }).CountAsync(static group => group.All(row => row.Status == ContextStatus.Unavailable), ct),
        await database.Deliveries.CountAsync(row => (row.Status == DeliveryStatus.Blocked || row.Status == DeliveryStatus.Failed) && row.FinishedAt >= since, ct)
            // A later message that arrived shows that the target works again.
            + await database.Notifications.CountAsync(
                row => (row.Status == DeliveryStatus.Blocked || row.Status == DeliveryStatus.Failed) && row.FinishedAt >= since && !database.Notifications.Any(
                    other => other.Workspace == row.Workspace && other.Target == row.Target && other.Status == DeliveryStatus.Sent && other.FinishedAt > row.FinishedAt), ct));

    public Task<IReadOnlyDictionary<RunStatus, int>> CountRunsAsync(CancellationToken ct) => CountAsync(database.Runs.GroupBy(static row => row.Status), ct);

    public Task<IReadOnlyDictionary<FindingStatus, int>> CountFindingsAsync(CancellationToken ct) => CountAsync(database.Findings.GroupBy(static row => row.Status), ct);

    /// <summary>With a zero for every value that does not occur, so a line of a chart does not break off.</summary>
    private static async Task<IReadOnlyDictionary<TStatus, int>> CountAsync<TStatus, T>(IQueryable<IGrouping<TStatus, T>> groups, CancellationToken ct)
        where TStatus : struct, Enum
    {
        var counts = await groups.Select(static group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(static item => item.Key, static item => item.Count, ct);
        return Enum.GetValues<TStatus>().ToDictionary(static status => status, status => counts.GetValueOrDefault(status));
    }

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
            .If(filter.From is not null, row => row.At >= filter.From!.Value.ToUniversalTime())
            .If(filter.To is not null, row => row.At < filter.To!.Value.ToUniversalTime())
            .OrderByDescending(static row => row.Id).Take(page.Limit + 1)
            .Select(static row => new TrailEntry(row.Id, row.At, row.Actor, row.Channel, row.Command, row.Subject, row.Outcome, row.Detail, row.Reference)).ToListAsync(ct);
    }
}
