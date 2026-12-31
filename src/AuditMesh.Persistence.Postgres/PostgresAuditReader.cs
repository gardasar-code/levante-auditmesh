using System.Linq.Expressions;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresAuditReader(AuditMeshDbContext database) : IAuditReader
{
    public async Task<IReadOnlyList<AuditRun>> ListRunsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, RunFilter filter, PageRequest page, CancellationToken ct) => await If(
            If(
                If(
                    If(database.Runs.Where(row => row.Workspace == workspace), visible is not null, row => row.Repositories.All(id => visible!.Contains(id))),
                    filter.Status is not null, row => row.Status == filter.Status),
                filter.Repository is not null, row => row.Repositories.Contains(filter.Repository!.Value)),
            page.AfterId is not null, row => row.Id < page.AfterId)
        .OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

    public async Task<IReadOnlyList<Finding>> ListFindingsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter, PageRequest page, CancellationToken ct)
    {
        var rows = If(database.Findings.Where(row => row.Workspace == workspace), visible is not null, row => row.Repositories.All(id => visible!.Contains(id)));
        rows = If(rows, filter.Statuses is { Count: > 0 }, row => filter.Statuses!.Contains(row.Status));
        rows = If(rows, filter.Severities is { Count: > 0 }, row => filter.Severities!.Contains(row.Severity));
        rows = If(rows, filter.Repository is not null, row => row.Repositories.Contains(filter.Repository!.Value));
        rows = If(rows, filter.Rule is not null, row => row.Rule == filter.Rule);
        rows = If(rows, filter.Text is not null, row => EF.Functions.ILike(row.Title, Pattern(filter.Text!), "\\") || EF.Functions.ILike(row.Rule, Pattern(filter.Text!), "\\"));
        if (filter.Sort == FindingSort.Newest)
        {
            rows = If(rows, page.AfterId is not null, row => row.Id < page.AfterId);
            return await rows.OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
        }

        if (page.AfterSeverity is var (severity, id))
        {
            var lower = Enum.GetValues<Severity>().Where(item => item < severity).ToList();
            rows = rows.Where(row => lower.Contains(row.Severity) || (row.Severity == severity && row.Id < id));
        }

        // The names in the database have no useful order.
        return await rows
            .OrderByDescending(static row => row.Severity == Severity.Critical ? 4 : row.Severity == Severity.High ? 3 : row.Severity == Severity.Medium ? 2 : row.Severity == Severity.Low ? 1 : 0)
            .ThenByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AuditTask>> ListTasksAsync(Guid runId, AuditTaskStatus? status, PageRequest page, CancellationToken ct) => await If(
            If(database.Tasks.Where(row => row.RunId == runId), status is not null, row => row.Status == status),
            page.AfterId is not null, row => row.Id > page.AfterId)
        .OrderBy(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

    public async Task<IReadOnlyList<TaskAttempt>> ListAttemptsAsync(Guid runId, Guid taskId, PageRequest page, CancellationToken ct) => await If(
            database.Attempts.Where(row => row.TaskId == taskId && database.Tasks.Any(task => task.Id == taskId && task.RunId == runId)),
            page.AfterNumber is not null, row => row.Fencing < page.AfterNumber)
        .OrderByDescending(static row => row.Fencing).Take(page.Limit + 1).ToListAsync(ct);

#pragma warning disable CA1309 // Runs in the database, in the same order as the sorting.
    public async Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, UnitStatus? status, PageRequest page, CancellationToken ct) => await If(
            If(database.Units.Where(row => row.RunId == runId), status is not null, row => row.Status == status),
            page.After is not null, row => string.Compare(row.Key, page.After) > 0)
        .OrderBy(static row => row.Key).Take(page.Limit + 1).ToListAsync(ct);
#pragma warning restore CA1309

    public async Task<IReadOnlyDictionary<UnitStatus, int>> CountUnitsAsync(Guid runId, CancellationToken ct) => await database.Units
        .Where(row => row.RunId == runId).GroupBy(static row => row.Status).Select(static group => new { group.Key, Count = group.Count() })
        .ToDictionaryAsync(static item => item.Key, static item => item.Count, ct);

    public async Task<IReadOnlyDictionary<CandidateStatus, int>> CountCandidatesAsync(Guid runId, CancellationToken ct) => await database.Candidates
        .Where(row => row.RunId == runId).GroupBy(static row => row.Status).Select(static group => new { group.Key, Count = group.Count() })
        .ToDictionaryAsync(static item => item.Key, static item => item.Count, ct);

    public async Task<(int Calls, long Tokens)> CountExecutionsAsync(Guid runId, CancellationToken ct)
    {
        var sum = await database.Executions.Where(row => row.RunId == runId).GroupBy(static _ => 1)
            .Select(static group => new { Calls = group.Count(), Tokens = group.Sum(static row => row.CountedTokens) }).SingleOrDefaultAsync(ct);
        return (sum?.Calls ?? 0, sum?.Tokens ?? 0);
    }

    public async Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(Guid runId, CancellationToken ct) =>
        await database.Executions.Where(row => row.RunId == runId).ToListAsync(ct);

    public async Task<IReadOnlyList<RunFinding>> ListRunFindingsAsync(Guid runId, CancellationToken ct)
    {
        var found = await database.Findings
            .Where(row => database.FindingOccurrences.Any(seen => seen.RunId == runId && seen.FindingId == row.Id)
                || database.FindingEvents.Any(change => change.RunId == runId && change.FindingId == row.Id))
            .OrderBy(static row => row.Id).ToListAsync(ct);
        var events = (await database.FindingEvents.Where(row => row.RunId == runId).ToListAsync(ct)).ToLookup(static row => row.FindingId);
        return [.. found.Select(finding => new RunFinding(finding, events[finding.Id].MaxBy(static row => row.Version)))];
    }

    public async Task<IReadOnlyList<RunReportFile>> ListReportsAsync(Guid runId, CancellationToken ct) =>
        await database.Reports.Where(row => row.RunId == runId).OrderBy(static row => row.Format).ToListAsync(ct);

    public Task AddReportsAsync(IReadOnlyList<RunReportFile> reports, CancellationToken ct)
    {
        database.AddRange(reports);
        return database.SaveAsync(ct);
    }

    /// <summary>The text of a person is never a pattern.</summary>
    private static string Pattern(string text) => $"%{text.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal)}%";

    private static IQueryable<T> If<T>(IQueryable<T> rows, bool condition, Expression<Func<T, bool>> filter) => condition ? rows.Where(filter) : rows;
}
