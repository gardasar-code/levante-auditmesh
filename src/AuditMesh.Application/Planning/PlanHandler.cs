using System.Text.Json;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Planning;

public interface IPlanStore
{
    Task AddAsync(AuditPlan plan, CancellationToken ct);

    Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, CancellationToken ct);

    Task<AnalysisUnit?> FindUnitAsync(Guid runId, string key, CancellationToken ct);

    Task<IReadOnlyList<CoverageGap>> ListGapsAsync(Guid runId, CancellationToken ct);

    Task SetUnitStatusAsync(Guid runId, string key, UnitStatus status, string? reason, CancellationToken ct);

    /// <summary>Content hashes of all units of a repository that were ever checked.</summary>
    Task<IReadOnlySet<string>> ListCheckedAsync(WorkspaceId workspace, RepositoryId repository, CancellationToken ct);
}

/// <summary>Describes the snapshots and decides what is analyzed. No model takes part.</summary>
public sealed class PlanHandler(ISourceStore sources, IRunStore runs, IPlanStore plans) : IStageHandler
{
    public RunStage Stage => RunStage.Plan;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var reader = new InventoryReader(sources);
        List<PlanSource> plan = [];
        Dictionary<RepositoryId, bool> incremental = [];
        try
        {
            foreach (var snapshot in await runs.ListSnapshotsAsync(run.Id, ct))
            {
                var repository = settings.Repositories.First(item => item.Id == snapshot.Repository);
                IReadOnlySet<string> changed = snapshot.Baseline is { } baseline
                    ? (await sources.ListChangesAsync(run.Workspace, repository, baseline, snapshot.Commit, ct)).ToHashSet(StringComparer.Ordinal)
                    : new HashSet<string>();
                incremental[repository.Id] = snapshot.Baseline is not null;
                plan.Add(new PlanSource(
                    await reader.ReadAsync(run.Workspace, repository, settings.Limits, snapshot.Commit, ct),
                    repository,
                    changed,
                    await plans.ListCheckedAsync(run.Workspace, repository.Id, ct)));
            }
        }
        catch (SourceException exception)
        {
            return exception.Retryable
                ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task))
                : new TaskOutcome.Blocked(exception.Message);
        }

        var created = AuditPlanner.Create(run, settings.Limits, plan, incremental);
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
                    }),
                },
                AuditMeshJson.Options),
            [.. created.Units.Where(static unit => unit.Status == UnitStatus.Planned).Select(static unit => new NewTask(RunStage.Analyze, unit.Key))],
            Commit: token => plans.AddAsync(created, token));
    }
}
