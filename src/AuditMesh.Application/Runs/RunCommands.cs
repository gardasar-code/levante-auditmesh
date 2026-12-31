using System.Globalization;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>Asks for an audit. The answer comes at once, the work is done by the queue.</summary>
public sealed record StartRun : ICommand
{
    public static string Name => "run.start";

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

    public string Subject => ScheduleId is null ? Workspace.Value : $"{Workspace}/{ScheduleId}";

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

public sealed record CancelRun(string IdempotencyKey, WorkspaceId Workspace, Guid RunId) : ICommand
{
    public static string Name => "run.cancel";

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

public sealed record PauseSchedule(string IdempotencyKey, WorkspaceId Workspace, string ScheduleId, bool Paused, long ExpectedVersion) : ICommand
{
    public static string Name => "schedule.pause";

    public string Subject => $"{Workspace}/{ScheduleId}";

    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.ManageSchedules, Workspace);
}

public sealed record RunReference(Guid Id, RunStatus Status);

public sealed record ScheduleState(string Id, bool Paused, long Version);

/// <summary>Use cases that change runs and schedules.</summary>
public sealed class RunCommands(
    CommandExecutor executor, IRunStore runs, ITaskQueue queue, ISettingsStore settings, IScheduleStore schedules, IAgentCallStore calls, TimeProvider time)
{
    public Task<RunReference> StartAsync(AccessContext access, StartRun command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var workspace = Narrow(await settings.FindAsync(request.Workspace, token) ?? throw new ObjectNotFoundException(), request);
            var repositories = Scope(workspace, request);
            var now = time.GetUtcNow();
            var (run, created) = await runs.AddAsync(
                new AuditRun
                {
                    Id = Guid.CreateVersion7(now),
                    Workspace = request.Workspace,
                    Repositories = repositories,
                    Mode = request.Mode,
                    Trigger = request.ScheduleId is null ? RunTrigger.Manual : RunTrigger.Schedule,
                    TriggerKey = request.ScheduleId is null ? $"manual/{access.Actor}/{request.IdempotencyKey}" : request.IdempotencyKey,
                    ScheduleId = request.ScheduleId,
                    RequestedBy = access.Actor,
                    Configuration = workspace.ToJson(),
                    ConfigurationHash = workspace.Hash(),
                    CreatedAt = now,
                },
                token);
            if (created)
            {
                await queue.AddAsync(run.Id, [new NewTask(RunStage.Acquire)], token);
            }

            return new RunReference(run.Id, run.Status);
        },
        ct);

    /// <summary>Called by the scheduler. The planned moment is the identity: a repeated event gives the same run.</summary>
    public async Task<RunReference?> StartScheduledAsync(WorkspaceId workspace, string scheduleId, DateTimeOffset planned, CancellationToken ct)
    {
        if (await schedules.FindAsync(workspace, scheduleId, ct) is not { Active: true, Paused: false }
            || (await settings.FindAsync(workspace, ct))?.Schedules.FirstOrDefault(item => item.Id == scheduleId) is not { } schedule)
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
        async (request, token) => Reference(await queue.CancelRunAsync((await FindAsync(access, request.Workspace, request.RunId, token)).Id, token)),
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
