using System.Diagnostics;
using System.Text.Json;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>
/// Freezes the commits of all repositories of a run. They are stored together or not at all, and all later stages use only them.
/// </summary>
public sealed class AcquireHandler(ISourceStore sources, IRunStore runs) : IStageHandler
{
    public RunStage Stage => RunStage.Acquire;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        List<RunSnapshot> snapshots = [];
        foreach (var repository in settings.Repositories.Where(item => run.Repositories.Contains(item.Id)))
        {
            using var activity = AuditTelemetry.StartAcquire(repository.Id.Value);
            try
            {
                var revision = run is { PinnedCommit: { } commit, PinnedRef: { } reference }
                    ? await sources.AcquireCommitAsync(run.Workspace, repository, reference, commit, ct)
                    : await sources.AcquireAsync(run.Workspace, repository, ct);
                activity?.SetTag("auditmesh.commit", revision.Commit.Value);
                var (baseline, reason) = run.Proposal is not null ? await CommonAsync(run, repository, revision, ct)
                    : run.Mode == RunMode.Incremental ? await BaselineAsync(run, repository, revision, ct) : default;
                snapshots.Add(new RunSnapshot
                {
                    RunId = run.Id,
                    Repository = repository.Id,
                    Ref = revision.Ref,
                    Commit = revision.Commit,
                    Tree = revision.Tree,
                    Baseline = baseline,
                    FullReason = reason,
                });
            }
            catch (SourceException exception)
            {
                activity?.SetStatus(ActivityStatusCode.Error);
                var message = $"{repository.Id}: {exception.Message}";
                return exception.Retryable ? new TaskOutcome.Retry(message, QueueProcessor.Backoff(task.Task)) : new TaskOutcome.Blocked(message);
            }
        }

        return new TaskOutcome.Completed(
            JsonSerializer.Serialize(new { repositories = snapshots.Count }, AuditMeshJson.Options),
            Commit: token => runs.AddSnapshotsAsync(snapshots, token));
    }

    /// <summary>A proposal is compared with the place where it left the branch, whatever was audited before.</summary>
    private async Task<(CommitSha? Baseline, string? FullReason)> CommonAsync(AuditRun run, RepositorySettings repository, SourceRevision revision, CancellationToken ct) =>
        await sources.FindCommonAsync(run.Workspace, repository, revision.Commit, ct) is { } common
            ? (common, null)
            : throw new SourceException("The change has no common history with the branch of the settings.", retryable: false);

    private async Task<(CommitSha? Baseline, string? FullReason)> BaselineAsync(
        AuditRun run, RepositorySettings repository, SourceRevision revision, CancellationToken ct)
    {
        if (await runs.FindLastCommitAsync(run.Workspace, repository.Id, revision.Ref, ct) is not { } baseline)
        {
            return (null, "There is no finished audit of this branch.");
        }

        var problem = await sources.FindBaselineProblemAsync(run.Workspace, repository, baseline, revision.Commit, ct);
        return problem is null ? (baseline, null) : (null, problem);
    }
}
