using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>Compares periods and audits, always over the same repositories on both sides (ADR-027).</summary>
public sealed class HistoryQueries(IHistoryReader history, ISettingsStore settings, IRunStore runs, IPlanStore plans, TimeProvider time)
{
    /// <summary>Steps in one period.</summary>
    public const int Steps = 6;

    public async Task<TrendsView> GetTrendsAsync(AccessContext access, WorkspaceId workspace, int? days, RepositoryId? repository, CancellationToken ct)
    {
        if (days is < 1 or > OverviewQueries.MaxDays)
        {
            throw new InvalidCommandException($"The number of days has to be from 1 to {OverviewQueries.MaxDays}.");
        }

        access.Demand(AccessRight.Read, workspace, repository is { } asked ? [asked] : []);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        List<RepositoryId> scope = [.. current.Repositories.Select(static item => item.Id).Where(id => access.CanSee(workspace, id) && (repository is null || id == repository))];
        if (repository is not null && scope.Count == 0)
        {
            throw new ObjectNotFoundException();
        }

        var length = TimeSpan.FromDays(days ?? OverviewQueries.DefaultDays);
        var end = time.GetUtcNow();
        var (start, middle) = (end - (2 * length), end - length);
        var visible = access.VisibleRepositories(workspace);
        // The first point looks one more period back.
        var audits = await history.ListAuditsAsync(workspace, visible, start - length, ct);
        var first = await history.ListFirstCompleteAsync(workspace, visible, ct);
        var findings = await history.ListFindingsAsync(workspace, scope, ct);

        List<RepositoryPeriods> periods = [.. scope.Select(id => new RepositoryPeriods(id, Coverage(id, start, middle), Coverage(id, middle, end)))];
        var compared = periods.Where(static item => item is { Previous: PeriodCoverage.Complete, Current: PeriodCoverage.Complete }).Select(static item => item.Repository).ToHashSet();
        List<FindingHistory> counted = [.. findings.Where(item => item.Finding.Repositories.All(compared.Contains))];
        return new TrendsView
        {
            Compared = [.. compared],
            Previous = Count(start, middle),
            Current = Count(middle, end),
            Repositories = periods,
            Points = [.. Enumerable.Range(0, (2 * Steps) + 1).Select(step => Point(start + (step * length / Steps)))],
        };

        PeriodCoverage Coverage(RepositoryId id, DateTimeOffset from, DateTimeOffset to)
        {
            var own = audits.Where(item => item.FinishedAt >= from && item.FinishedAt < to && item.Repositories.Contains(id)).ToList();
            return own.Exists(static item => item.Status == RunStatus.Succeeded) ? PeriodCoverage.Complete
                : own.Count > 0 ? PeriodCoverage.Partial
                : first.TryGetValue(id, out var moment) && moment < from ? PeriodCoverage.Stale : PeriodCoverage.None;
        }

        PeriodView Count(DateTimeOffset from, DateTimeOffset to) => new(
            from,
            to,
            counted.Count(item => item.IsOpenAt(to)),
            counted.Count(item => In(item.Finding.FirstObservedAt, from, to)),
            counted.Count(item => item.Events.Any(change => change.Status == FindingStatus.Resolved && In(change.At, from, to))),
            counted.Count(item => item.Events.Any(change => change.Status == FindingStatus.Regressed && In(change.At, from, to))),
            counted.Count(item => item.Events.LastOrDefault(change => change.Status == FindingStatus.Resolved && In(change.At, from, to))?.Resolution == Resolution.SameCode));

        static bool In(DateTimeOffset moment, DateTimeOffset from, DateTimeOffset to) => moment >= from && moment < to;

        TrendPoint Point(DateTimeOffset at)
        {
            var known = scope.Where(id => first.TryGetValue(id, out var moment) && moment <= at).ToList();
            var fresh = known.Count(id => audits.Any(item => item.Status == RunStatus.Succeeded && item.FinishedAt <= at && item.FinishedAt > at - length && item.Repositories.Contains(id)));
            var open = findings.Where(item => item.IsOpenAt(at)).ToList();
            return new TrendPoint(at, open.Count, open.Count(static item => item.Finding.Severity >= Severity.High), fresh, known.Count - fresh, scope.Count - known.Count);
        }
    }

    public async Task<RunComparison> CompareAsync(AccessContext access, WorkspaceId workspace, Guid id, Guid baseId, CancellationToken ct)
    {
        var after = await FindAsync(id);
        var before = await FindAsync(baseId);
        if (before.FinishedAt is not { } beforeEnd || after.FinishedAt is not { } afterEnd || beforeEnd >= afterEnd)
        {
            throw new InvalidCommandException("Both audits have to be finished, and the one to compare with has to be the earlier one.");
        }

        if (before.Proposal is not null || after.Proposal is not null || before.Repair is not null || after.Repair is not null)
        {
            throw new InvalidCommandException("The audit of a proposed change is not a state of the branch, so there is nothing to compare.");
        }

        List<RepositoryId> common = [.. after.Repositories.Intersect(before.Repositories)];
        var (oldCommits, newCommits) = (await CommitsAsync(baseId), await CommitsAsync(id));
        var findings = await history.ListFindingsAsync(workspace, common, ct);
        var remaining = findings.Where(item => item.IsOpenAt(afterEnd) && item.StatusAt(afterEnd) == item.StatusAt(beforeEnd)).Select(static item => item.Finding).ToList();
        return new RunComparison
        {
            Base = RunView.From(before),
            Run = RunView.From(after),
            Repositories = [.. common.Select(item => new ComparedRepository(item, oldCommits.GetValueOrDefault(item), newCommits.GetValueOrDefault(item)))],
            OnlyInBase = [.. before.Repositories.Except(common)],
            OnlyInRun = [.. after.Repositories.Except(common)],
            BaseUnits = await history.CountUnitsAsync(baseId, common, ct),
            Units = await history.CountUnitsAsync(id, common, ct),
            BaseOpen = findings.Count(item => item.IsOpenAt(beforeEnd)),
            Open = findings.Count(item => item.IsOpenAt(afterEnd)),
            Findings =
            [
                .. findings.Select(item => (item.Finding, Before: item.StatusAt(beforeEnd), After: item.StatusAt(afterEnd)))
                    .Where(static item => item.After is not null && item.After != item.Before)
                    .OrderByDescending(static item => item.Finding.Severity).ThenByDescending(static item => item.Finding.Id)
                    .Select(static item => new ChangedFinding(FindingView.From(item.Finding), item.Before, item.After!.Value)),
            ],
            Remaining = new RemainingFindings(
                remaining.Count,
                [.. remaining.OrderByDescending(static item => item.Severity).ThenByDescending(static item => item.Id).Take(RemainingFindings.Limit).Select(FindingView.From)]),
            Links = await history.HasGraphAsync(baseId, ct) && await history.HasGraphAsync(id, ct)
                ? Compare(await plans.ListEdgesAsync(baseId, ct), await plans.ListEdgesAsync(id, ct), common, before.Repositories.ToHashSet().SetEquals(after.Repositories))
                : null,
        };

        async Task<AuditRun> FindAsync(Guid runId)
        {
            access.Demand(AccessRight.Read, workspace);
            var run = await runs.FindAsync(workspace, runId, ct) ?? throw new ObjectNotFoundException();
            access.Demand(AccessRight.Read, workspace, run.Repositories);
            return run;
        }

        async Task<Dictionary<RepositoryId, CommitSha?>> CommitsAsync(Guid runId) =>
            (await runs.ListSnapshotsAsync(runId, ct)).ToDictionary(static item => item.Repository, static item => (CommitSha?)item.Commit);
    }

    /// <summary>An unknown side can be a repository that only the other audit had, so such links are compared only within equal scopes.</summary>
    internal static LinkChanges Compare(IReadOnlyList<GraphEdge> before, IReadOnlyList<GraphEdge> after, IReadOnlyCollection<RepositoryId> common, bool sameScope)
    {
        var old = before.Where(Fits).ToDictionary(static edge => edge.Key);
        var next = after.Where(Fits).ToDictionary(static edge => edge.Key);
        List<(GraphEdge Before, GraphEdge After)> both = [.. next.Values.Where(edge => old.ContainsKey(edge.Key)).Select(edge => (old[edge.Key], edge))];
        List<ChangedLink> changed = [.. both.Where(static pair => Facts(pair.Before) != Facts(pair.After)).Select(static pair => new ChangedLink(LinkView.From(pair.Before), LinkView.From(pair.After)))];
        return new LinkChanges(
            [.. next.Values.Where(edge => !old.ContainsKey(edge.Key)).Select(LinkView.From)],
            [.. old.Values.Where(edge => !next.ContainsKey(edge.Key)).Select(LinkView.From)],
            changed,
            both.Count - changed.Count,
            before.Concat(after).Where(edge => !Fits(edge)).DistinctBy(static edge => edge.Key).Count());

        bool Fits(GraphEdge edge) => sameScope || (edge.Consumer is { } consumer && edge.Provider is { } provider && common.Contains(consumer) && common.Contains(provider));

        static (EdgeOrigin Origin, EdgeStrength Strength, VersionState Version, string? Consumer, string? Provider) Facts(GraphEdge edge) =>
            (edge.Origin, edge.Strength, edge.Version, edge.ConsumerVersion, edge.ProviderVersion);
    }
}
