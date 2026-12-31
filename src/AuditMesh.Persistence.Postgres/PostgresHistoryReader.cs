using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresHistoryReader(AuditMeshDbContext database) : IHistoryReader
{
    private static readonly RunStatus[] Final = [.. Enum.GetValues<RunStatus>().Where(static status => status.IsFinal())];

    public async Task<IReadOnlyList<PastAudit>> ListAuditsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, DateTimeOffset since, CancellationToken ct) => await database
        .FilterRuns(workspace, visible, new RunFilter())
        .Where(row => row.Mode != RunMode.CrossRepository && row.Proposal == null && row.Repair == null && Final.Contains(row.Status) && row.FinishedAt >= since)
        .Select(static row => new PastAudit(row.FinishedAt!.Value, row.Status, row.Repositories)).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<RepositoryId, DateTimeOffset>> ListFirstCompleteAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct) => await database
        .FilterRuns(workspace, visible, new RunFilter(RunStatus.Succeeded)).Where(static row => row.Mode != RunMode.CrossRepository && row.Proposal == null && row.Repair == null && row.FinishedAt != null)
        .SelectMany(static row => row.Repositories, static (row, repository) => new { row.FinishedAt, Repository = repository })
        .GroupBy(static item => item.Repository).Select(static group => new { group.Key, First = group.Min(static item => item.FinishedAt!.Value) })
        .ToDictionaryAsync(static item => item.Key, static item => item.First, ct);

    // All of them are read: the state at an earlier moment is not in the row. Enough for tens of thousands of findings.
    public async Task<IReadOnlyList<FindingHistory>> ListFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId> repositories, CancellationToken ct)
    {
        var rows = database.FilterFindings(workspace, repositories, new FindingFilter());
        var events = (await database.FindingEvents.Where(change => rows.Any(row => row.Id == change.FindingId)).OrderBy(static row => row.Version).ToListAsync(ct))
            .ToLookup(static row => row.FindingId);
        return [.. (await rows.ToListAsync(ct)).Select(row => new FindingHistory(row, [.. events[row.Id]]))];
    }

    public async Task<UnitCounts> CountUnitsAsync(Guid runId, IReadOnlyCollection<RepositoryId> repositories, CancellationToken ct)
    {
        var counts = await database.Units.Where(row => row.RunId == runId && repositories.Contains(row.Repository)
                && (row.RelatedRepository == null || repositories.Contains(row.RelatedRepository.Value)))
            .GroupBy(static row => row.Status).Select(static group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(static item => item.Key, static item => item.Count, ct);
        return new UnitCounts(
            counts.GetValueOrDefault(UnitStatus.Planned), counts.GetValueOrDefault(UnitStatus.Checked), counts.GetValueOrDefault(UnitStatus.Reused),
            counts.GetValueOrDefault(UnitStatus.Deferred), counts.GetValueOrDefault(UnitStatus.Failed));
    }

    public Task<bool> HasGraphAsync(Guid runId, CancellationToken ct) =>
        database.Tasks.AnyAsync(row => row.RunId == runId && row.Stage == RunStage.Plan && row.Status == AuditTaskStatus.Completed, ct);
}
