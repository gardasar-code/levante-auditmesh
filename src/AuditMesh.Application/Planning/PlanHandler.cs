using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Planning;

public interface IPlanStore
{
    Task AddAsync(AuditPlan plan, CancellationToken ct);

    Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, CancellationToken ct);

    Task<AnalysisUnit?> FindUnitAsync(Guid runId, string key, CancellationToken ct);

    Task<IReadOnlyList<GraphEdge>> ListEdgesAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyList<CoverageGap>> ListGapsAsync(Guid runId, CancellationToken ct);

    Task<IReadOnlyList<ContextCall>> ListContextAsync(Guid runId, CancellationToken ct);

    Task SetUnitStatusAsync(Guid runId, string key, UnitStatus status, string? reason, CancellationToken ct);

    /// <summary>
    /// Content hashes of all units of a repository that were ever checked to the end. A stopped run and a statement without an answer do not
    /// count: what was seen there never became a finding.
    /// </summary>
    Task<IReadOnlySet<string>> ListCheckedAsync(WorkspaceId workspace, RepositoryId repository, CancellationToken ct);
}

/// <summary>Describes the snapshots and decides what is analyzed. No model takes part.</summary>
public sealed class PlanHandler(
    ISourceStore sources, IRunStore runs, IPlanStore plans, IFindingStore findings, ContextCollector collector, CodeIndexer indexer, ICodeFactsStore facts,
    AlertSelector selector, IAlertStore alerts, IArtifactStore artifacts, IYamlDocuments yaml, AgentOptions agents) : IStageHandler
{
    public RunStage Stage => RunStage.Plan;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var reader = new InventoryReader(sources, yaml);
        List<PlanSource> plan = [];
        List<GraphSource> graph = [];
        List<CodeIndex> indexes = [];
        List<SelectedAlerts> selected = [];
        Dictionary<RepositoryId, bool> incremental = [];
        IReadOnlyList<NewTask> rechecks;
        IReadOnlyList<CoverageGap> left;
        try
        {
            foreach (var snapshot in await runs.ListSnapshotsAsync(run.Id, ct))
            {
                var repository = settings.Repositories.First(item => item.Id == snapshot.Repository);
                IReadOnlySet<string> changed = snapshot.Baseline is { } baseline
                    ? (await sources.ListChangesAsync(run.Workspace, repository, baseline, snapshot.Commit, ct)).ToHashSet(StringComparer.Ordinal)
                    : new HashSet<string>();
                incremental[repository.Id] = snapshot.Baseline is not null;
                var inventory = await reader.ReadAsync(run.Workspace, repository, settings.Limits, snapshot.Commit, ct);
                selected.Add(await selector.SelectAsync(run, settings, repository, snapshot.Commit, inventory, ct));
                plan.Add(new PlanSource(inventory, repository, changed, await plans.ListCheckedAsync(run.Workspace, repository.Id, ct)) { Alerts = selected[^1].Alerts });
                graph.Add(new GraphSource(
                    snapshot, inventory.Contracts, snapshot.Baseline is { } earlier ? await reader.ReadContractsAsync(run.Workspace, repository, settings.Limits, earlier, ct) : null));
                indexes.Add(await indexer.IndexAsync(run, repository, inventory, ct));
            }

            (rechecks, left) = await RechecksAsync(run, settings.Limits, plan, incremental, ct);
        }
        catch (SourceException exception)
        {
            return exception.Retryable
                ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task))
                : new TaskOutcome.Blocked(exception.Message);
        }

        var created = AuditPlanner.Create(
            run, AgentBudget.Narrow(settings.Limits, settings.Repositories.SelectMany(static item => item.Profiles).Distinct().Select(profile => agents.For(settings.AgentFor(profile).Provider))), plan, incremental, GraphBuilder.Build(run.Id, settings, graph));
        var context = await collector.CollectAsync(run, settings, created, graph.ToDictionary(static item => item.Snapshot.Repository, static item => item.Snapshot.Commit), ct);
        return new TaskOutcome.Completed(
            JsonSerializer.Serialize(
                new
                {
                    repositories = plan.Select(static item => new
                    {
                        id = item.Settings.Id,
                        item.Inventory.Technologies,
                        manifests = item.Inventory.Manifests.Count,
                        entryPoints = item.Inventory.EntryPoints.Count,
                        item.Inventory.Tests,
                        files = item.Inventory.Files.Count,
                        unreadable = item.Inventory.Contracts.Unreadable,
                    }),
                    links = created.Edges.Count(static edge => edge.Consumer is not null && edge.Provider is not null),
                    unknownLinks = created.Edges.Count(static edge => edge.Consumer is not null && edge.Strength == EdgeStrength.Unknown),
                },
                AuditMeshJson.Options),
            [
                .. created.Units.Where(static unit => unit.Status == UnitStatus.Planned).Select(static unit => new NewTask(RunStage.Analyze, unit.Key)),
                .. rechecks,
            ],
            Commit: async token =>
            {
                foreach (var artifact in context.Artifacts.Concat(indexes.SelectMany(static index => index.Artifacts)).Concat(selected.SelectMany(static item => item.Artifacts)))
                {
                    await artifacts.AddAsync(artifact, token);
                }

                await facts.AddAsync([.. indexes.SelectMany(static index => index.References)], token);
                await alerts.AddUsesAsync([.. selected.SelectMany(static item => item.Uses)], token);
                await plans.AddAsync(created with { Context = context.Calls, Gaps = [.. created.Gaps, .. left, .. indexes.SelectMany(static index => index.Gaps)] }, token);
            });
    }

    /// <summary>
    /// Known findings are looked at again, the longest unchecked first. An incremental run takes only those whose files changed since the
    /// last look at them, which can be longer ago than the last run. What does not fit stays as it is and is named. Resolved ones belong to
    /// it too: after a fix is taken back the old content counts as already checked, and the analysis would not see it.
    /// </summary>
    private async Task<(IReadOnlyList<NewTask> Tasks, IReadOnlyList<CoverageGap> Left)> RechecksAsync(
        AuditRun run, LimitSettings limits, IReadOnlyList<PlanSource> plan, Dictionary<RepositoryId, bool> incremental, CancellationToken ct)
    {
        List<Finding> known =
        [
            .. (await findings.ListAsync(run.Workspace, [FindingStatus.Open, FindingStatus.Regressed], ct))
                .Concat(await findings.ListAsync(run.Workspace, [FindingStatus.Resolved], ct))
                .Where(finding => finding.Repositories.All(incremental.ContainsKey)
                    && (run.Mode != RunMode.CrossRepository || RuleCatalog.ProfileOf(finding.Rule) == AuditProfiles.Contracts)),
        ];
        var looks = await findings.ListLastLooksAsync(known, ct);
        var commits = (await runs.ListSnapshotsAsync(run.Id, ct)).ToDictionary(static item => item.Repository, static item => item.Commit);
        Dictionary<(RepositoryId, CommitSha), IReadOnlySet<string>?> changes = [];
        List<NewTask> tasks = [];
        List<EvidenceAnchor> left = [];
        foreach (var finding in known)
        {
            var look = looks[finding.Id];
            var due = false;
            foreach (var anchor in look.Anchors)
            {
                due = due || (incremental[anchor.Repository] ? await IsChangedAsync(anchor, look) : finding.Status != FindingStatus.Resolved);
            }

            if (due && tasks.Count < limits.MaxUnits)
            {
                tasks.Add(new NewTask(RunStage.Verify, Recheck.Key(finding.Id)));
            }
            else if (due)
            {
                left.AddRange(look.Anchors);
            }
        }

        return (
            tasks,
            [
                .. left.GroupBy(static anchor => anchor.Repository, static anchor => anchor.Path).Select(group => new CoverageGap
                {
                    RunId = run.Id,
                    Repository = group.Key,
                    Kind = GapKind.NotRechecked,
                    Reason = $"The limit of {limits.MaxUnits} checks of known findings (limits.maxUnits) is reached. The next audit goes on with them.",
                    Files = group.Distinct(StringComparer.Ordinal).Count(),
                    Examples = [.. group.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(CoverageGap.MaxExamples)],
                }),
            ]);

        async Task<bool> IsChangedAsync(EvidenceAnchor anchor, LastLook look)
        {
            if (!look.Commits.TryGetValue(anchor.Repository, out var seen))
            {
                return true;
            }

            if (!changes.TryGetValue((anchor.Repository, seen), out var changed))
            {
                var source = plan.First(item => item.Settings.Id == anchor.Repository);
                // Without the old commit nobody can say what has changed, so the finding is looked at.
                changed = await sources.FindBaselineProblemAsync(run.Workspace, source.Settings, seen, commits[anchor.Repository], ct) is null
                    ? (await sources.ListChangesAsync(run.Workspace, source.Settings, seen, commits[anchor.Repository], ct)).ToHashSet(StringComparer.Ordinal)
                    : null;
                changes.Add((anchor.Repository, seen), changed);
            }

            return changed?.Contains(anchor.Path) ?? true;
        }
    }
}
