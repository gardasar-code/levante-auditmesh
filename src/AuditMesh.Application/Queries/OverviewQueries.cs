using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>The workspace as a whole: numbers and the state of its repositories, only of what the caller sees.</summary>
public sealed class OverviewQueries(IOverviewReader reader, ISettingsStore settings, Patches patches, TimeProvider time)
{
    public const int DefaultDays = 30;
    public const int MaxDays = 365;
    private static readonly TimeSpan Soon = TimeSpan.FromDays(7);

    public async Task<OverviewView> GetAsync(AccessContext access, WorkspaceId workspace, int? days, CancellationToken ct)
    {
        if (days is < 1 or > MaxDays)
        {
            throw new InvalidCommandException($"The number of days has to be from 1 to {MaxDays}.");
        }

        var repositories = await ListRepositoriesAsync(access, workspace, ct);
        var visible = access.VisibleRepositories(workspace);
        var now = time.GetUtcNow();
        var since = now.AddDays(-(days ?? DefaultDays));
        var last = repositories.Select(static item => item.Last?.Units).OfType<UnitCounts>().ToList();
        return new OverviewView
        {
            Since = since,
            Runs = await reader.CountRunsAsync(workspace, visible, since, ct),
            Findings = await reader.CountFindingsAsync(workspace, visible, ct),
            Undecided = await reader.CountFindingsAsync(workspace, visible, new FindingFilter([FindingStatus.Open, FindingStatus.Regressed], Decided: false), ct),
            RepairsWaiting = await reader.CountFindingsAsync(workspace, visible, new FindingFilter(Ids: await patches.ListWaitingAsync(access, workspace, ct)), ct),
            EndingBefore = now + Soon,
            DecisionsEnding = await reader.CountFindingsAsync(workspace, visible, new FindingFilter(EndsBefore: now + Soon), ct),
            Changes = new FindingChanges(
                await reader.CountFindingsAsync(workspace, visible, new FindingFilter(NewSince: since), ct),
                await reader.CountFindingsAsync(workspace, visible, new FindingFilter([FindingStatus.Resolved], ChangedSince: since), ct),
                await reader.CountFindingsAsync(workspace, visible, new FindingFilter([FindingStatus.Regressed], ChangedSince: since), ct)),
            Repositories = new RepositoryCounts(repositories.Count, Count(RepositoryCoverage.Complete), Count(RepositoryCoverage.Incomplete), Count(RepositoryCoverage.Unknown)),
            Units = new UnitCounts(
                last.Sum(static item => item.Planned), last.Sum(static item => item.Checked), last.Sum(static item => item.Reused), last.Sum(static item => item.Deferred),
                last.Sum(static item => item.Failed)),
            LastComplete = await reader.FindLastCompleteAsync(workspace, visible, ct) is { } run ? RunView.From(run) : null,
            Usage = await reader.SumUsageAsync(workspace, visible, since, ct),
        };

        int Count(RepositoryCoverage coverage) => repositories.Count(item => item.Coverage == coverage);
    }

    public async Task<RepositoryState> GetRepositoryAsync(AccessContext access, WorkspaceId workspace, RepositoryId repository, CancellationToken ct) =>
        (await ListRepositoriesAsync(access, workspace, ct)).FirstOrDefault(item => item.Id == repository) ?? throw new ObjectNotFoundException();

    /// <summary>In the order of the settings.</summary>
    public async Task<IReadOnlyList<RepositoryState>> ListRepositoriesAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        var visible = access.VisibleRepositories(workspace);
        var last = await reader.ListLastAuditsAsync(workspace, visible, complete: false, ct);
        var complete = await reader.ListLastAuditsAsync(workspace, visible, complete: true, ct);
        var without = await reader.ListWithoutResultsAsync(workspace, visible, ct);
        var links = await reader.ListLastWithLinksAsync(workspace, visible, ct);
        var open = await reader.CountOpenFindingsAsync(workspace, visible, ct);
        return
        [
            .. current.Repositories.Where(item => access.CanSee(workspace, item.Id)).Select(item => new RepositoryState
            {
                Id = item.Id,
                Branch = item.Branch,
                Profiles = item.Profiles,
                Tags = item.Tags,
                Last = last.GetValueOrDefault(item.Id),
                Later = without.GetValueOrDefault(item.Id) is { } later && later.RunId != last.GetValueOrDefault(item.Id)?.RunId ? later : null,
                LinksRunId = links.TryGetValue(item.Id, out var linked) ? linked : null,
                LastComplete = complete.GetValueOrDefault(item.Id),
                Coverage = last.GetValueOrDefault(item.Id) is not { } audit ? RepositoryCoverage.Unknown
                    : audit.Status == Domain.Runs.RunStatus.Succeeded ? RepositoryCoverage.Complete : RepositoryCoverage.Incomplete,
                OpenFindings = open.GetValueOrDefault(item.Id),
            }),
        ];
    }
}
