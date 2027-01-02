using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>Asks an agent for a repair. It is written and tested here and changes nothing outside.</summary>
/// <param name="IdempotencyKey">Chosen by the caller.</param>
/// <param name="Workspace">Workspace of the finding.</param>
/// <param name="FindingId">What to repair.</param>
/// <param name="Commit">The commit the caller has read about.</param>
public sealed record RequestPatch(string IdempotencyKey, WorkspaceId Workspace, Guid FindingId, CommitSha Commit) : ICommand
{
    public static string Name => "patch.request";

    public string Subject => $"{Workspace}/{FindingId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace);
}

/// <summary>Allows to publish exactly the patch with this hash.</summary>
public sealed record ApprovePatch(string IdempotencyKey, WorkspaceId Workspace, Guid PatchId, string ContentHash) : ICommand
{
    public static string Name => "patch.approve";

    public string Subject => $"{Workspace}/{PatchId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.Remediate, Workspace);
}

/// <summary>Refuses a patch, or takes its branch and its request back.</summary>
/// <param name="IdempotencyKey">Chosen by the caller.</param>
/// <param name="Workspace">Workspace of the patch.</param>
/// <param name="PatchId">The patch.</param>
/// <param name="Reason">For the next reader. Callers of the time before it do not send one.</param>
public sealed record WithdrawPatch(string IdempotencyKey, WorkspaceId Workspace, Guid PatchId, string? Reason = null) : ICommand
{
    public static string Name => "patch.withdraw";

    public string Subject => $"{Workspace}/{PatchId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.Remediate, Workspace);
}

/// <summary>Continues what was blocked. The approval still covers the same patch only.</summary>
public sealed record RetryPatch(string IdempotencyKey, WorkspaceId Workspace, Guid PatchId) : ICommand
{
    public static string Name => "patch.retry";

    public string Subject => $"{Workspace}/{PatchId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.Remediate, Workspace);
}

/// <summary>Why nobody can allow a proposed repair.</summary>
public enum PatchObstacle
{
    /// <summary>No test has shown the defect.</summary>
    NotTested,

    /// <summary>The test does not show the repair.</summary>
    NotProved,

    /// <summary>The settings had no place for it.</summary>
    NoPlace,

    /// <summary>The settings name another place now, or none.</summary>
    OtherPlace,

    /// <summary>Somebody decided about the finding, or a check changed it.</summary>
    FindingChanged,

    /// <summary>Another repair of the finding is outside already.</summary>
    AnotherPublished,
    Expired,
}

public sealed record PatchView : ICommandResult
{
    public required Guid Id { get; init; }

    public required Guid FindingId { get; init; }

    Guid ICommandResult.Reference => FindingId;

    public required RepositoryId Repository { get; init; }

    /// <summary>The only commit the patch is for.</summary>
    public required CommitSha Commit { get; init; }

    public required Guid RunId { get; init; }

    public required PatchStatus Status { get; init; }

    public required PatchCheck Check { get; init; }

    public required string? Reason { get; init; }

    /// <summary>An approval names it. The artifact with this SHA-256 is the patch.</summary>
    public required string? ContentHash { get; init; }

    /// <summary>Null: it cannot be published.</summary>
    public required string? Destination { get; init; }

    public required string Branch { get; init; }

    /// <summary>The pull or merge request.</summary>
    public required string? Url { get; init; }

    public required string RequestedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public required string? ApprovedBy { get; init; }

    public required DateTimeOffset? ApprovedAt { get; init; }

    public required string? WithdrawnBy { get; init; }

    public string? WithdrawalReason { get; init; }

    /// <summary>It is proposed, and nothing stands in the way of an approval.</summary>
    public required bool CanBeApproved { get; init; }

    /// <summary>Only of a proposed one that cannot be approved.</summary>
    public PatchObstacle? Obstacle { get; init; }

    /// <param name="patch">The patch.</param>
    /// <param name="run">Its run.</param>
    /// <param name="obstacle">Of a proposed patch.</param>
    public static PatchView From(Patch patch, AuditRun? run, PatchObstacle? obstacle)
    {
        // The run ended before it could say anything about the patch.
        var lost = patch.Status == PatchStatus.Requested && run is null or { Status: RunStatus.Failed or RunStatus.Cancelled };
        return new PatchView
        {
            Id = patch.Id,
            FindingId = patch.FindingId,
            Repository = patch.Repository,
            Commit = patch.Commit,
            RunId = patch.RunId,
            Status = lost ? PatchStatus.Failed : patch.Status,
            Check = patch.Check,
            Reason = lost ? run?.StatusReason : patch.Reason,
            ContentHash = patch.ContentHash,
            Destination = patch.Destination,
            Branch = patch.Branch,
            Url = patch.Url,
            RequestedBy = patch.RequestedBy,
            CreatedAt = patch.CreatedAt,
            ExpiresAt = patch.ExpiresAt,
            ApprovedBy = patch.ApprovedBy,
            ApprovedAt = patch.ApprovedAt,
            WithdrawnBy = patch.WithdrawnBy,
            WithdrawalReason = patch.WithdrawalReason,
            CanBeApproved = patch.Status == PatchStatus.Proposed && obstacle is null,
            Obstacle = patch.Status == PatchStatus.Proposed ? obstacle : null,
        };
    }
}

/// <param name="Summary">Words of the agent.</param>
/// <param name="Diff">Unified diff. Values that look like credentials are removed.</param>
/// <param name="Patch">The patch.</param>
public sealed record PatchDetails(PatchView Patch, string? Summary, string? Diff);

/// <param name="Problem">Why no repair can be asked for. Null: it can.</param>
/// <param name="Commit">The commit the finding was seen in last.</param>
/// <param name="Destination">Where an approved repair would be published.</param>
/// <param name="Items">The newest first.</param>
public sealed record FindingPatches(string? Problem, CommitSha? Commit, string? Destination, IReadOnlyList<PatchView> Items);

/// <summary>Requests, approvals and withdrawals of repairs (ADR-036).</summary>
public sealed class Patches(
    CommandExecutor executor, ISettingsStore settings, IFindingStore findings, IPatchStore store, IRunStore runs, RunCommands commands, ArtifactService storage,
    IEnumerable<IPatchPublisher> publishers, TimeProvider time)
{
    private static readonly TimeSpan Validity = TimeSpan.FromDays(7);

    public Task<PatchView> RequestAsync(AccessContext access, RequestPatch command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            await store.LockAsync(request.Workspace, token);
            var finding = await FindFindingAsync(access, AccessRight.ManageRuns, request.Workspace, request.FindingId, token);
            var workspace = await settings.FindAsync(request.Workspace, token) ?? throw new ObjectNotFoundException();
            var (problem, commit, repository) = await ExamineAsync(finding, workspace, token);
            if (problem is not null)
            {
                throw new InvalidCommandException(problem);
            }

            if (commit != request.Commit)
            {
                throw new InvalidCommandException("The finding was seen in another commit since then. Read it again.");
            }

            var now = time.GetUtcNow();
            var id = Guid.CreateVersion7(now);
            var run = await commands.AddRepairAsync(access, workspace, repository!.Id, id, token);
            var patch = new Patch
            {
                Id = id,
                Workspace = request.Workspace,
                FindingId = finding.Id,
                FindingVersion = finding.Version,
                Repository = repository.Id,
                Commit = request.Commit,
                RunId = run.Id,
                Destination = Describe(repository),
                RequestedBy = access.Actor,
                CreatedAt = now,
                ExpiresAt = now + Validity,
                AvailableAt = now,
            };
            await store.AddAsync(patch, token);
            return await ViewAsync(patch, token);
        },
        ct);

    public Task<PatchView> ApproveAsync(AccessContext access, ApprovePatch command, CancellationToken ct) => ChangeAsync(
        access,
        command,
        command.Workspace,
        command.PatchId,
        async (patch, now, token) =>
        {
            if (patch.ContentHash is null || patch.ContentHash != command.ContentHash)
            {
                throw new InvalidCommandException("The approval is for another content.");
            }

            if (patch.Status != PatchStatus.Proposed)
            {
                throw new InvalidCommandException("Only a new patch can be approved. Ask for another one.");
            }

            if (await FindObstacleAsync(patch, token) is { } obstacle)
            {
                throw new InvalidCommandException(obstacle switch
                {
                    PatchObstacle.NotTested or PatchObstacle.NotProved => "Only a patch that a test has shown to work can be published.",
                    PatchObstacle.NoPlace or PatchObstacle.OtherPlace => "The settings do not allow to publish repairs of this repository, or the project has changed since the patch was made.",
                    PatchObstacle.FindingChanged => "The finding has changed since the patch was made. Ask for another one.",
                    PatchObstacle.AnotherPublished => "Another patch for this finding is published already. Withdraw it first.",
                    _ => "Only a new patch can be approved. Ask for another one.",
                });
            }

            return patch with { Status = PatchStatus.Approved, ApprovedBy = access.Actor, ApprovedAt = now, AvailableAt = now, Reason = null };
        },
        ct);

    public Task<PatchView> WithdrawAsync(AccessContext access, WithdrawPatch command, CancellationToken ct) => ChangeAsync(
        access,
        command,
        command.Workspace,
        command.PatchId,
        (patch, now, _) =>
        {
            if (patch.LeaseExpiresAt > now)
            {
                throw new InvalidCommandException("It is being published at this moment. Try again in a minute.");
            }

            return Task.FromResult(patch with
            {
                Status = patch switch
                {
                    { Status: PatchStatus.Proposed } or { Status: PatchStatus.Approved, Fencing: 0 } => PatchStatus.Withdrawn,
                    // Once an attempt has begun, something of it can be outside, whatever the attempt said.
                    { Status: PatchStatus.Approved or PatchStatus.Published or PatchStatus.Blocked } => PatchStatus.Withdrawing,
                    _ => throw new InvalidCommandException("There is nothing to withdraw."),
                },
                WithdrawnBy = access.Actor,
                WithdrawnAt = now,
                WithdrawalReason = command.Reason is null ? null : PersonReason.Require(command.Reason),
                AvailableAt = now,
                // A worker that is late can store nothing any more.
                LeaseExpiresAt = null,
                Attempts = 0,
                Reason = null,
            });
        },
        ct);

    public Task<PatchView> RetryAsync(AccessContext access, RetryPatch command, CancellationToken ct) => ChangeAsync(
        access,
        command,
        command.Workspace,
        command.PatchId,
        static (patch, now, _) => patch.Status == PatchStatus.Blocked
            ? Task.FromResult(patch with { Status = patch.WithdrawnBy is null ? PatchStatus.Approved : PatchStatus.Withdrawing, AvailableAt = now, Attempts = 0, Reason = null })
            : throw new InvalidCommandException("Only a blocked patch can be repeated."),
        ct);

    public async Task<FindingPatches> ListAsync(AccessContext access, WorkspaceId workspace, Guid findingId, CancellationToken ct)
    {
        var finding = await FindFindingAsync(access, AccessRight.Read, workspace, findingId, ct);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        var (problem, commit, repository) = await ExamineAsync(finding, current, ct);
        List<PatchView> items = [];
        foreach (var patch in await store.ListAsync(workspace, findingId, ct))
        {
            items.Add(await ViewAsync(patch, ct));
        }

        return new FindingPatches(problem, commit, repository is null ? null : Describe(repository), items);
    }

    /// <summary>Findings with a repair that an administrator can allow now.</summary>
    public async Task<IReadOnlyList<Guid>> ListWaitingAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        var now = time.GetUtcNow();
        return
        [
            .. (await store.ListCurrentAsync(workspace, ct)).GroupBy(static patch => patch.FindingId)
                .Where(group => group.Any(patch => patch.Status == PatchStatus.Proposed && FindObstacle(patch, patch.FindingVersion, FindPlace(current, patch), group, now) is null))
                .Select(static group => group.Key),
        ];
    }

    public async Task<PatchDetails> GetAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        var patch = await FindAsync(access, AccessRight.Read, workspace, id, ct);
        var file = patch.ContentHash is null ? null
            : JsonSerializer.Deserialize<PatchFile>((await storage.ReadAsync(access, workspace, patch.ContentHash, ct)).Bytes, AuditMeshJson.Options)!;
        return new PatchDetails(await ViewAsync(patch, ct), file?.Summary, file?.Diff);
    }

    private Task<PatchView> ChangeAsync<TCommand>(
        AccessContext access, TCommand command, WorkspaceId workspace, Guid id, Func<Patch, DateTimeOffset, CancellationToken, Task<Patch>> change, CancellationToken ct)
        where TCommand : ICommand => executor.ExecuteAsync(
            access,
            command,
            async (_, token) =>
            {
                await store.LockAsync(workspace, token);
                var (patch, now) = (await FindAsync(access, AccessRight.Remediate, workspace, id, token), time.GetUtcNow());
                var changed = await change(patch, now, token);
                await store.UpdateAsync(changed, token);
                return await ViewAsync(changed, token);
            },
            ct);

    private async Task<(string? Problem, CommitSha? Commit, RepositorySettings? Repository)> ExamineAsync(Finding finding, WorkspaceSettings workspace, CancellationToken ct)
    {
        if (finding.Repositories is not [var id])
        {
            return ("Only findings of a single repository can be repaired.", null, null);
        }

        if (workspace.Repositories.FirstOrDefault(item => item.Id == id) is not { Repair: not null } repository)
        {
            return ("The settings do not allow repairs for this repository.", null, null);
        }

        var commit = (await findings.GetLastDetailsAsync(finding.Id, ct)).Anchors[0].Commit;
        if (finding.Status is not (FindingStatus.Open or FindingStatus.Regressed))
        {
            return ("The finding needs no work.", commit, repository);
        }

        foreach (var patch in (await store.ListAsync(finding.Workspace, finding.Id, ct)).Where(item => item.FindingVersion == finding.Version))
        {
            if (IsPublic(patch))
            {
                return ("There is a published patch for this finding already.", commit, repository);
            }

            if (patch.Status == PatchStatus.Requested && await runs.FindAsync(finding.Workspace, patch.RunId, ct) is { } run && !run.Status.IsFinal())
            {
                return ("A patch for this finding is being written.", commit, repository);
            }
        }

        return (null, commit, repository);
    }

    private async Task<PatchView> ViewAsync(Patch patch, CancellationToken ct) => PatchView.From(
        patch, await runs.FindAsync(patch.Workspace, patch.RunId, ct), patch.Status == PatchStatus.Proposed ? await FindObstacleAsync(patch, ct) : null);

    private async Task<PatchObstacle?> FindObstacleAsync(Patch patch, CancellationToken ct) => FindObstacle(
        patch,
        (await findings.FindAsync(patch.Workspace, patch.FindingId, ct))?.Version,
        FindPlace(await settings.FindAsync(patch.Workspace, ct), patch),
        await store.ListAsync(patch.Workspace, patch.FindingId, ct),
        time.GetUtcNow());

    /// <summary>The only rule for the page, the numbers, the lists and the approval itself.</summary>
    private static PatchObstacle? FindObstacle(Patch patch, long? version, string? place, IEnumerable<Patch> ofFinding, DateTimeOffset now) => patch switch
    {
        { Check: PatchCheck.NotTested } => PatchObstacle.NotTested,
        { Check: not PatchCheck.Repaired } => PatchObstacle.NotProved,
        { Destination: null } => PatchObstacle.NoPlace,
        _ when patch.FindingVersion != version => PatchObstacle.FindingChanged,
        _ when patch.Destination != place => PatchObstacle.OtherPlace,
        _ when ofFinding.Any(item => item.Id != patch.Id && IsPublic(item) && item.FindingVersion == patch.FindingVersion) => PatchObstacle.AnotherPublished,
        _ when patch.ExpiresAt <= now => PatchObstacle.Expired,
        _ => null,
    };

    private string? FindPlace(WorkspaceSettings? workspace, Patch patch) =>
        workspace?.Repositories.FirstOrDefault(item => item.Id == patch.Repository) is { } repository ? Describe(repository) : null;

    /// <summary>Something of it is outside, or can be there at any moment.</summary>
    private static bool IsPublic(Patch patch) => patch.Status is PatchStatus.Approved or PatchStatus.Published or PatchStatus.Withdrawing or PatchStatus.Blocked;

    private async Task<Finding> FindFindingAsync(AccessContext access, AccessRight right, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        access.Demand(right, workspace);
        var finding = await findings.FindAsync(workspace, id, ct) ?? throw new ObjectNotFoundException();
        access.Demand(right, workspace, finding.Repositories);
        return finding;
    }

    private async Task<Patch> FindAsync(AccessContext access, AccessRight right, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        access.Demand(right, workspace);
        var patch = await store.FindAsync(workspace, id, ct) ?? throw new ObjectNotFoundException();
        access.Demand(right, workspace, [patch.Repository]);
        return patch;
    }

    private string? Describe(RepositorySettings repository) =>
        repository.Repair?.Publish is { } target ? PatchDestination.Of(publishers.First(item => item.Kind == target.Kind), target, repository.Branch) : null;
}
