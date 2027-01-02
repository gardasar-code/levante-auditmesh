using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresOverviewReader(AuditMeshDbContext database) : IOverviewReader
{
    private static readonly RunStatus[] Final = [.. Enum.GetValues<RunStatus>().Where(static status => status.IsFinal())];

    public async Task<IReadOnlyList<RunCount>> CountRunsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, DateTimeOffset since, CancellationToken ct) => [.. (await database
            .FilterRuns(workspace, visible, new RunFilter()).Where(row => !Final.Contains(row.Status) || row.CreatedAt >= since)
            .GroupBy(static row => row.Status).Select(static group => new { group.Key, Count = group.Count() }).ToListAsync(ct))
        .OrderBy(static item => item.Key).Select(static item => new RunCount(item.Key, item.Count))];

    public async Task<IReadOnlyList<FindingCount>> CountFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct) =>
        [.. (await database.FilterFindings(workspace, visible, new FindingFilter())
                .GroupBy(static row => new { row.Status, row.Severity }).Select(static group => new { group.Key.Status, group.Key.Severity, Count = group.Count() }).ToListAsync(ct))
            .OrderBy(static item => item.Status).ThenByDescending(static item => item.Severity).Select(static item => new FindingCount(item.Status, item.Severity, item.Count))];

    public Task<int> CountFindingsAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter, CancellationToken ct) =>
        database.FilterFindings(workspace, visible, filter).CountAsync(ct);

    public async Task<IReadOnlyDictionary<RepositoryId, int>> CountOpenFindingsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct) => await database
        .FilterFindings(workspace, visible, new FindingFilter([FindingStatus.Open, FindingStatus.Regressed])).SelectMany(static row => row.Repositories)
        .GroupBy(static id => id).Select(static group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(static item => item.Key, static item => item.Count, ct);

    public Task<AuditRun?> FindLastCompleteAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct) =>
        database.FilterRuns(workspace, visible, new RunFilter(RunStatus.Succeeded)).OfRepositories().OrderByDescending(static row => row.Id).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<RepositoryId, RepositoryAudit>> ListLastAuditsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, bool complete, CancellationToken ct)
    {
        // The ids grow with the time. PostgreSQL 18 has no maximum of them.
        var last = await database.FilterRuns(workspace, visible, new RunFilter()).OfRepositories()
            .Where(row => complete ? row.Status == RunStatus.Succeeded : Final.Contains(row.Status))
            .SelectMany(static row => row.Repositories, static (row, repository) => new { row.Id, Good = row.Status == RunStatus.Succeeded || row.Status == RunStatus.Partial, Repository = repository })
            .GroupBy(static item => item.Repository).Select(static group => new { Repository = group.Key, RunId = group.OrderByDescending(static item => item.Good).ThenByDescending(static item => item.Id).First().Id }).ToListAsync(ct);
        var ids = last.Select(static item => item.RunId).Distinct().ToList();
        var runs = await database.Runs.Where(row => ids.Contains(row.Id))
            .Select(static row => new { row.Id, row.Mode, row.Status, row.FinishedAt }).ToDictionaryAsync(static row => row.Id, ct);
        var commits = await database.Snapshots.Where(row => ids.Contains(row.RunId)).ToDictionaryAsync(static row => (row.RunId, row.Repository), static row => row.Commit, ct);
        var units = (await database.Units.Where(row => ids.Contains(row.RunId))
            .GroupBy(static row => new { row.RunId, row.Repository, row.Status }).Select(static group => new { group.Key, Count = group.Count() }).ToListAsync(ct))
            .ToLookup(static item => (item.Key.RunId, item.Key.Repository), static item => (item.Key.Status, item.Count));
        var files = (await database.Gaps.Where(row => ids.Contains(row.RunId) && row.Kind != GapKind.WithoutFacts && row.Kind != GapKind.NotRechecked)
            .GroupBy(static row => new { row.RunId, row.Repository }).Select(static group => new { group.Key, Files = group.Sum(static row => row.Files) }).ToListAsync(ct))
            .ToDictionary(static item => (item.Key.RunId, item.Key.Repository), static item => item.Files);
        var elsewhere = (await database.CheckedElsewhere(workspace).Where(row => ids.Contains(row.RunId))
            .GroupBy(static row => new { row.RunId, row.Repository }).Select(static group => new { group.Key, Count = group.Count() }).ToListAsync(ct))
            .ToDictionary(static item => (item.Key.RunId, item.Key.Repository), static item => item.Count);
        return last.ToDictionary(static item => item.Repository, item =>
        {
            var (run, key) = (runs[item.RunId], (item.RunId, item.Repository));
            var counts = units[key].ToDictionary(static unit => unit.Status, static unit => unit.Count);
            return new RepositoryAudit(
                run.Id, run.Mode, run.Status, run.FinishedAt, commits.TryGetValue(key, out var commit) ? commit : null,
                UnitCounts.From(counts), files.GetValueOrDefault(key), elsewhere.GetValueOrDefault(key));
        });
    }

    public async Task<IReadOnlyDictionary<RepositoryId, WithoutResults>> ListWithoutResultsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct) => (await database
            .FilterRuns(workspace, visible, new RunFilter()).OfRepositories().Where(static row => Final.Contains(row.Status))
            .SelectMany(static row => row.Repositories, static (row, repository) => new { row.Id, row.Status, row.FinishedAt, Repository = repository })
            .GroupBy(static item => item.Repository).Select(static group => group.OrderByDescending(static item => item.Id).First()).ToListAsync(ct))
        .Where(static item => item.Status is not (RunStatus.Succeeded or RunStatus.Partial))
        .ToDictionary(static item => item.Repository, static item => new WithoutResults(item.Id, item.Status, item.FinishedAt));

    public async Task<IReadOnlyDictionary<RepositoryId, Guid>> ListLastWithLinksAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, CancellationToken ct) => await database
            .FilterRuns(workspace, visible, new RunFilter()).WithResults().Where(static row => row.Repositories.Count > 1)
            .SelectMany(static row => row.Repositories, static (row, repository) => new { row.Id, Repository = repository })
            .GroupBy(static item => item.Repository).Select(static group => new { group.Key, RunId = group.OrderByDescending(static item => item.Id).First().Id })
            .ToDictionaryAsync(static item => item.Key, static item => item.RunId, ct);

    public async Task<UsageTotals> SumUsageAsync(WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, DateTimeOffset since, CancellationToken ct)
    {
        var runs = database.FilterRuns(workspace, visible, new RunFilter());
        var sum = await database.Executions.Where(row => row.StartedAt >= since && runs.Any(run => run.Id == row.RunId)).GroupBy(static _ => 1)
            .Select(static group => new
            {
                Calls = group.Count(),
                Without = group.Count(static row => row.InputTokens == null || row.OutputTokens == null),
                AnyInput = group.Any(static row => row.InputTokens != null),
                AnyOutput = group.Any(static row => row.OutputTokens != null),
                Input = group.Sum(static row => row.InputTokens),
                Output = group.Sum(static row => row.OutputTokens),
            }).SingleOrDefaultAsync(ct);
        return sum is null ? new UsageTotals(0, 0, null, null) : new UsageTotals(sum.Calls, sum.Without, sum.AnyInput ? sum.Input : null, sum.AnyOutput ? sum.Output : null);
    }
}
