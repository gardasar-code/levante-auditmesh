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
        rows = If(rows, page.AfterId is not null, row => row.Id < page.AfterId);
        return await rows.OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AuditTask>> ListTasksAsync(Guid runId, AuditTaskStatus? status, PageRequest page, CancellationToken ct) => await If(
            If(database.Tasks.Where(row => row.RunId == runId), status is not null, row => row.Status == status),
            page.AfterId is not null, row => row.Id > page.AfterId)
        .OrderBy(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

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

    private static IQueryable<T> If<T>(IQueryable<T> rows, bool condition, Expression<Func<T, bool>> filter) => condition ? rows.Where(filter) : rows;
}
