using System.Diagnostics;
using System.Globalization;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>Asks for an audit. The answer comes at once, the work is done by the queue.</summary>
public sealed record StartRun : IApprovable
{
    public static string Name => "run.start";

    AccessRight IApprovable.Right => AccessRight.ManageRuns;

    public required string IdempotencyKey { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required RunMode Mode { get; init; }

    public string? Group { get; init; }

    /// <summary>Without a group and repositories the whole workspace is audited.</summary>
    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    /// <summary>One of the agents in the settings. It does the analysis; the check stays with the agent the settings name for it.</summary>
    public AgentChoice? Agent { get; init; }

    /// <summary>A smaller budget than the one in the settings.</summary>
    public int? MaxTokens { get; init; }

    /// <summary>Set only by the scheduler.</summary>
    public string? ScheduleId { get; init; }

    /// <summary>Set only for an event of a git server.</summary>
    public ReportedCommit? Commit { get; init; }

    public string Subject => ScheduleId is null ? Workspace.Value : $"{Workspace}/{ScheduleId}";

    string? ICommand.Detail => Trail.Label(Mode);

    public void Authorize(AccessContext access)
    {
        if (Repositories.Count > 0)
        {
            access.Demand(AccessRight.ManageRuns, Workspace, Repositories);
        }
        else
        {
            access.DemandWholeWorkspace(AccessRight.ManageRuns, Workspace);
        }
    }
}

/// <param name="Ref">The full name of the git reference.</param>
/// <param name="Commit">The commit it had.</param>
/// <param name="Proposal">Number of the pull or merge request. Null: the commit is on the branch of the settings.</param>
public sealed record ReportedCommit(string Ref, CommitSha Commit, int? Proposal);

public sealed record CancelRun(string IdempotencyKey, WorkspaceId Workspace, Guid RunId) : IApprovable
{
    public static string Name => "run.cancel";

    AccessRight IApprovable.Right => AccessRight.ManageRuns;

    public string Subject => $"{Workspace}/{RunId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace);
}

/// <summary>Continues a blocked or deferred run after an operator removed the reason.</summary>
public sealed record ResumeRun(string IdempotencyKey, WorkspaceId Workspace, Guid RunId) : ICommand
{
    public static string Name => "run.resume";

    public string Subject => $"{Workspace}/{RunId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace);
}

/// <summary>Ends a blocked or deferred run with the answers it has. The rest counts as not checked.</summary>
public sealed record FinishRun(string IdempotencyKey, WorkspaceId Workspace, Guid RunId) : ICommand
{
    public static string Name => "run.finish";

    public string Subject => $"{Workspace}/{RunId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace);
}

/// <summary>Asks to look at a finding again. The answer is an ordinary full audit of its repositories, with the same budget and the same checks.</summary>
public sealed record RecheckFinding(string IdempotencyKey, WorkspaceId Workspace, Guid FindingId) : IApprovable
{
    public static string Name => "finding.recheck";

    AccessRight IApprovable.Right => AccessRight.ManageRuns;

    public string Subject => $"{Workspace}/{FindingId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace);
}

public sealed record PauseSchedule(string IdempotencyKey, WorkspaceId Workspace, string ScheduleId, bool Paused, long ExpectedVersion) : ICommand
{
    public static string Name => "schedule.pause";

    public string Subject => $"{Workspace}/{ScheduleId}";

    string? ICommand.Detail => Paused ? "paused" : "continued";

    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.ManageSchedules, Workspace);
}

public sealed record RunReference(Guid Id, RunStatus Status) : ICommandResult
{
    Guid ICommandResult.Reference => Id;
}

public sealed record ScheduleState(string Id, bool Paused, long Version);

/// <summary>Use cases that change runs and schedules.</summary>
public sealed class RunCommands(
    CommandExecutor executor, IRunStore runs, ITaskQueue queue, ISettingsStore settings, IScheduleStore schedules, IAgentCallStore calls, IFindingStore findings,
    QueueOptions options, TimeProvider time)
{
    public Task<RunReference> StartAsync(AccessContext access, StartRun command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var workspace = Narrow(await settings.FindAsync(request.Workspace, token) ?? throw new ObjectNotFoundException(), request);
            return await AddAsync(
                access, workspace, Scope(workspace, request), request.Mode,
                request.ScheduleId is null && request.Commit is null ? $"manual/{access.Actor}/{request.IdempotencyKey}" : request.IdempotencyKey, request.ScheduleId, request.Commit, token);
        },
        ct);

    public Task<RunReference> RecheckAsync(AccessContext access, RecheckFinding command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var finding = await findings.FindAsync(request.Workspace, request.FindingId, token) ?? throw new ObjectNotFoundException();
            access.Demand(AccessRight.ManageRuns, request.Workspace, finding.Repositories);
            if (finding.Status is not (FindingStatus.Open or FindingStatus.Regressed or FindingStatus.Resolved))
            {
                throw new InvalidCommandException("A person decided about this finding. Reopen it first.");
            }

            var workspace = await settings.FindAsync(request.Workspace, token) ?? throw new ObjectNotFoundException();
            if (finding.Repositories.Except(workspace.Repositories.Select(static item => item.Id)).Any())
            {
                throw new InvalidCommandException("A repository of this finding is not in the settings any more.");
            }

            return await AddAsync(access, workspace, finding.Repositories, RunMode.Full, $"recheck/{access.Actor}/{request.IdempotencyKey}", scheduleId: null, commit: null, token);
        },
        ct);

    /// <summary>A part of the command that asks for a patch.</summary>
    internal Task<RunReference> AddRepairAsync(AccessContext access, WorkspaceSettings workspace, RepositoryId repository, Guid patchId, CancellationToken ct) =>
        AddAsync(access, workspace, [repository], RunMode.Full, $"repair/{patchId}", scheduleId: null, commit: null, ct, patchId);

    /// <summary>Called by the scheduler. The planned moment is the identity: a repeated event gives the same run.</summary>
    public async Task<RunReference?> StartScheduledAsync(WorkspaceId workspace, string scheduleId, DateTimeOffset planned, CancellationToken ct)
    {
        if (await schedules.FindAsync(workspace, scheduleId, ct) is not { Active: true, Paused: false } schedule)
        {
            return null;
        }

        var access = new AccessContext
        {
            Actor = "scheduler",
            Role = Role.Operator,
            Channel = AccessChannel.Internal,
            Grants = [new WorkspaceGrant { Workspace = workspace }],
        };
        return await StartAsync(
            access,
            new StartRun
            {
                IdempotencyKey = string.Create(CultureInfo.InvariantCulture, $"schedule/{workspace}/{scheduleId}/{planned.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}"),
                Workspace = workspace,
                Mode = schedule.Mode,
                Group = schedule.Group,
                Repositories = schedule.Repositories,
                ScheduleId = scheduleId,
            },
            ct);
    }

    public Task<RunReference> CancelAsync(AccessContext access, CancelRun command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) => Reference(await queue.CancelRunAsync((await FindAsync(access, request.Workspace, request.RunId, token)).Id, access.Actor, token)),
        ct);

    public Task<RunReference> ResumeAsync(AccessContext access, ResumeRun command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var run = await FindAsync(access, request.Workspace, request.RunId, token);
            if (run.Status is RunStatus.Blocked or RunStatus.Deferred)
            {
                await calls.ResetAsync([.. WorkspaceSettings.FromJson(run.Configuration).KnownAgents.Select(static item => item.Provider).Distinct()], token);
            }

            return Reference(await queue.ResumeRunAsync(run.Id, token));
        },
        ct);

    public Task<RunReference> FinishAsync(AccessContext access, FinishRun command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) => await queue.FinishRunAsync((await FindAsync(access, request.Workspace, request.RunId, token)).Id, token) is { } run
            ? Reference(run)
            : throw new InvalidCommandException("No agent has answered yet, so there is nothing to finish with. Continue or cancel the run."),
        ct);

    public Task<ScheduleState> PauseAsync(AccessContext access, PauseSchedule command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var schedule = await schedules.FindAsync(request.Workspace, request.ScheduleId, token) ?? throw new ObjectNotFoundException();
            VersionConflictException.ThrowIfDifferent(request.ExpectedVersion, schedule.Version);
            var changed = schedule with { Paused = request.Paused, Version = schedule.Version + 1 };
            await schedules.UpdateAsync(changed, token);
            return new ScheduleState(changed.Id, changed.Paused, changed.Version);
        },
        ct);

    private async Task<RunReference> AddAsync(
        AccessContext access, WorkspaceSettings workspace, IReadOnlyList<RepositoryId> repositories, RunMode mode, string key, string? scheduleId,
        ReportedCommit? commit, CancellationToken ct, Guid? repair = null)
    {
        var now = time.GetUtcNow();
        var requested = new AuditRun
        {
            Id = Guid.CreateVersion7(now),
            Workspace = workspace.Id,
            Repositories = repositories,
            Mode = mode,
            Trigger = commit is not null ? RunTrigger.Webhook : scheduleId is not null ? RunTrigger.Schedule : RunTrigger.Manual,
            TriggerKey = key,
            ScheduleId = scheduleId,
            RequestedBy = access.Actor,
            PinnedCommit = commit?.Commit,
            PinnedRef = commit?.Ref,
            Proposal = commit?.Proposal,
            Repair = repair,
            Configuration = workspace.ToJson(),
            ConfigurationHash = workspace.Hash(),
            CreatedAt = now,
        };
        using var trace = AuditTelemetry.StartRun(requested);
        var (run, created) = await runs.AddAsync(requested with { TraceParent = trace?.Id }, ct);
        if (!created && trace is not null)
        {
            // The same request again: the audit already has a trace.
            trace.ActivityTraceFlags = ActivityTraceFlags.None;
        }

        if (created)
        {
            // The exception takes the new run back.
            if (await runs.CountWaitingAsync(workspace.Id, ct) > options.MaxWaitingRuns)
            {
                throw new QueueFullException(options.MaxWaitingRuns);
            }

            // Nobody waits for the previous commit of the same change any more.
            foreach (var older in commit is null ? [] : (await runs.ListActiveAsync(workspace.Id, access.Actor, commit.Ref, ct)).Where(id => id != run.Id))
            {
                await queue.CancelRunAsync(older, access.Actor, ct);
            }

            await queue.AddAsync(run.Id, [new NewTask(RunStage.Acquire)], ct);
        }

        return Reference(run);
    }

    /// <summary>A run that touches a repository outside the grant looks missing.</summary>
    private async Task<AuditRun> FindAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        var run = await runs.FindAsync(workspace, id, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.ManageRuns, workspace, run.Repositories);
        return run;
    }

    private static RunReference Reference(AuditRun run) => new(run.Id, run.Status);

    /// <summary>A request chooses among what the settings allow and can only lower the budget.</summary>
    private static WorkspaceSettings Narrow(WorkspaceSettings workspace, StartRun request)
    {
        if (request.MaxTokens is { } tokens)
        {
            workspace = tokens >= 1 && tokens <= workspace.Limits.MaxTokens
                ? workspace with { Limits = workspace.Limits with { MaxTokens = tokens } }
                : throw new InvalidCommandException($"The budget has to be from 1 to {workspace.Limits.MaxTokens} tokens.");
        }

        return request.Agent is not { } agent ? workspace
            : !workspace.KnownAgents.Contains(agent) ? throw new InvalidCommandException("The settings of the workspace do not name this agent.")
            : workspace with
            {
                Provider = agent.Provider,
                Model = agent.Model,
                Agents = workspace.Agents with { Verification = workspace.Agents.Verification ?? workspace.DefaultAgent, Profiles = new Dictionary<string, AgentChoice>() },
            };
    }

    private static IReadOnlyList<RepositoryId> Scope(WorkspaceSettings workspace, StartRun request)
    {
        if (request.Group is not null && request.Repositories.Count > 0)
        {
            throw new InvalidCommandException("Use either a group or repositories.");
        }

        if (request.Group is not null)
        {
            return (workspace.Groups.FirstOrDefault(group => group.Id == request.Group)
                ?? throw new InvalidCommandException("There is no group with this id.")).Members;
        }

        var known = workspace.Repositories.Select(static item => item.Id).ToList();
        return request.Repositories.Count == 0 ? known
            : request.Repositories.Except(known).Any() ? throw new ObjectNotFoundException()
            : [.. request.Repositories.Distinct()];
    }
}
