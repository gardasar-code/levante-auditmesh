using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresAuditReader(AuditMeshDbContext database) : IAuditReader
{
    private const int MaxReasons = 50;

    public async Task<IReadOnlyList<AuditRun>> ListRunsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, RunFilter filter, PageRequest page, CancellationToken ct) => await database
        .FilterRuns(workspace, visible, filter).If(page.AfterId is not null, row => row.Id < page.AfterId)
        .OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, RunResults>> CountResultsAsync(IReadOnlyCollection<Guid> runs, CancellationToken ct)
    {
        var units = await database.Units.Where(row => runs.Contains(row.RunId)).GroupBy(static row => row.RunId)
            .Select(static group => new { group.Key, All = group.Count(), Done = group.Count(static row => row.Status == UnitStatus.Checked || row.Status == UnitStatus.Reused) }).ToListAsync(ct);
        var found = await database.FindingOccurrences.Where(row => runs.Contains(row.RunId)).GroupBy(static row => row.RunId)
            .Select(static group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(static item => item.Key, static item => item.Count, ct);
        var proposals = await database.Runs.Where(row => runs.Contains(row.Id) && row.Proposal != null).Select(static row => row.Id).ToListAsync(ct);
        return units.ToDictionary(static item => item.Key, item => new RunResults(item.Done, item.All, proposals.Contains(item.Key) ? null : found.GetValueOrDefault(item.Key)));
    }

    public async Task<IReadOnlyList<(RunStage Stage, AuditTaskStatus Status, int Count, DateTimeOffset AvailableAt)>> CountTasksAsync(Guid runId, CancellationToken ct) =>
    [
        .. (await database.Tasks.Where(row => row.RunId == runId).GroupBy(static row => new { row.Stage, row.Status })
            .Select(static group => new { group.Key.Stage, group.Key.Status, Count = group.Count(), AvailableAt = group.Min(static row => row.AvailableAt) }).ToListAsync(ct))
        .Select(static item => (item.Stage, item.Status, item.Count, item.AvailableAt)),
    ];

    public Task<AuditRun?> FindRunBeforeAsync(AuditRun run, CancellationToken ct) => database.Runs
        .Where(row => row.Workspace == run.Workspace && row.Id != run.Id && row.Status == RunStatus.Running && row.Repositories.Any(id => run.Repositories.Contains(id)))
        .OrderBy(static row => row.StartedAt).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<Finding>> ListFindingsAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter, PageRequest page, CancellationToken ct)
    {
        var rows = database.FilterFindings(workspace, visible, filter);
        if (filter.Sort == FindingSort.Newest)
        {
            return await rows.If(page.AfterId is not null, row => row.Id < page.AfterId).OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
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

    public async Task<IReadOnlyList<AuditTask>> ListTasksAsync(Guid runId, AuditTaskStatus? status, PageRequest page, CancellationToken ct) => await database.Tasks
        .Where(row => row.RunId == runId).If(status is not null, row => row.Status == status).If(page.AfterId is not null, row => row.Id > page.AfterId)
        .OrderBy(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

    public async Task<IReadOnlyList<TaskAttempt>> ListAttemptsAsync(Guid runId, Guid taskId, PageRequest page, CancellationToken ct) => await database.Attempts
        .Where(row => row.TaskId == taskId && database.Tasks.Any(task => task.Id == taskId && task.RunId == runId))
        .If(page.AfterNumber is not null, row => row.Fencing < page.AfterNumber)
        .OrderByDescending(static row => row.Fencing).Take(page.Limit + 1).ToListAsync(ct);

#pragma warning disable CA1309 // Runs in the database, in the same order as the sorting.
    public async Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, UnitStatus? status, string? file, PageRequest page, CancellationToken ct) => await database.Units
        .Where(row => row.RunId == runId).If(status is not null, row => row.Status == status)
        .If(file is not null, row => row.Files.Concat(row.RelatedFiles).Any(path => EF.Functions.ILike(path, AuditFilters.Pattern(file!), "\\")))
        .If(page.After is not null, row => string.Compare(row.Key, page.After) > 0)
        .OrderBy(static row => row.Key).Take(page.Limit + 1).ToListAsync(ct);
#pragma warning restore CA1309

    public async Task<IReadOnlyList<ProfileCoverage>> CountUnitsAsync(Guid runId, CancellationToken ct) =>
    [
        .. (await database.Units.Where(row => row.RunId == runId)
            .GroupBy(static row => new { row.Profile, row.Status }).Select(static group => new { group.Key.Profile, group.Key.Status, Count = group.Count() }).ToListAsync(ct))
            .GroupBy(static item => item.Profile).OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => new ProfileCoverage(group.Key, UnitCounts.From(group.ToDictionary(static item => item.Status, static item => item.Count)))),
    ];

    public async Task<IReadOnlyDictionary<(RepositoryId Repository, string ContentHash), CheckedByView>> ListCheckedByAsync(
        WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, IReadOnlyCollection<string> hashes, CancellationToken ct) => hashes.Count == 0
        ? new Dictionary<(RepositoryId, string), CheckedByView>()
        : (await database.CheckedUnits(workspace).Where(row => hashes.Contains(row.ContentHash))
            .Join(database.FilterRuns(workspace, visible, new RunFilter()), static row => row.RunId, static run => run.Id, static (row, run) => new { row.Repository, row.ContentHash, run.Id, run.FinishedAt })
            .Distinct().ToListAsync(ct))
        .GroupBy(static item => (item.Repository, item.ContentHash))
        .ToDictionary(static group => group.Key, static group => group.OrderByDescending(static item => item.FinishedAt).Select(static item => new CheckedByView(item.Id, item.FinishedAt)).First());

    public Task<int> CountElsewhereAsync(AuditRun run, CancellationToken ct) => database.CheckedElsewhere(run.Workspace).CountAsync(row => row.RunId == run.Id, ct);

    public async Task<IReadOnlyList<OpenUnitsView>> ListOpenUnitsAsync(Guid runId, CancellationToken ct) => (await database.Units
            .Where(row => row.RunId == runId && (row.Status == UnitStatus.Deferred || row.Status == UnitStatus.Failed)).GroupBy(static row => new { row.Status, row.Reason })
            .Select(static group => new { group.Key.Status, group.Key.Reason, Count = group.Count(), Example = group.Min(static row => row.Key) })
            .OrderByDescending(static item => item.Count).ThenBy(static item => item.Example).Take(MaxReasons).ToListAsync(ct))
        .ConvertAll(static item => new OpenUnitsView(item.Status, item.Reason, item.Count, item.Example!));

    public async Task<IReadOnlyList<Candidate>> ListCandidatesAsync(Guid runId, CandidateStatus? status, PageRequest page, CancellationToken ct) => await database.Candidates
        .Where(row => row.RunId == runId).If(status is not null, row => row.Status == status).If(page.AfterId is not null, row => row.Id > page.AfterId)
        .OrderBy(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

    public Task<Candidate?> FindCandidateAsync(Guid runId, Guid id, CancellationToken ct) =>
        database.Candidates.SingleOrDefaultAsync(row => row.RunId == runId && row.Id == id, ct);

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

    public async Task<IReadOnlyList<ReportView>> ListReportStatesAsync(AuditRun run, CancellationToken ct) => await (
        from report in database.Reports
        join file in database.Artifacts on report.Sha256 equals file.Sha256
        where report.RunId == run.Id && file.Workspace == run.Workspace
        orderby report.Format
        select new ReportView(report.Format, report.Sha256, file.ExpiresAt, file.RemovedAt != null)).ToListAsync(ct);

    public async Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(Guid runId, bool failed, PageRequest page, CancellationToken ct) => await database.Executions
        .Where(row => row.RunId == runId).If(failed, static row => row.Failure != null).If(page.AfterId is not null, row => row.Id > page.AfterId)
        .OrderBy(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);

    public Task<AgentExecution?> FindExecutionAsync(Guid runId, Guid id, CancellationToken ct) =>
        database.Executions.SingleOrDefaultAsync(row => row.RunId == runId && row.Id == id, ct);

    public Task AddReportsAsync(IReadOnlyList<RunReportFile> reports, CancellationToken ct)
    {
        database.AddRange(reports);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, AuditRun>> ListLastScheduledAsync(WorkspaceId workspace, CancellationToken ct)
    {
        var last = await database.Runs.Where(row => row.Workspace == workspace && row.ScheduleId != null)
            .GroupBy(static row => row.ScheduleId).Select(static group => group.OrderByDescending(static row => row.Id).First().Id).ToListAsync(ct);
        return await database.Runs.Where(row => last.Contains(row.Id)).ToDictionaryAsync(static row => row.ScheduleId!, ct);
    }

    public async Task<IReadOnlyDictionary<string, MissedView>> ListMissedAsync(WorkspaceId workspace, DateTimeOffset since, CancellationToken ct) =>
        await database.Schedules.Where(row => row.Workspace == workspace && row.MissedAt > since)
            .ToDictionaryAsync(static row => row.Id, static row => new MissedView(row.MissedCount, row.MissedAt!.Value, row.MissedReason!.Value), ct);

    public async Task<IReadOnlyDictionary<string, ProviderDay>> SumProvidersAsync(DateTimeOffset since, CancellationToken ct) => (await database.Executions
            .Where(row => row.StartedAt >= since).GroupBy(static row => row.Provider)
            .Select(static group => new
            {
                group.Key,
                Calls = group.Count(),
                Without = group.Count(static row => row.InputTokens == null || row.OutputTokens == null),
                Any = group.Any(static row => row.InputTokens != null || row.OutputTokens != null),
                Reported = group.Sum(static row => (row.InputTokens ?? 0) + (row.OutputTokens ?? 0)),
                Counted = group.Sum(static row => row.CountedTokens),
            }).ToListAsync(ct))
        .ToDictionary(static item => item.Key, static item => new ProviderDay(item.Calls, item.Without, item.Any ? item.Reported : null, item.Counted));
}
