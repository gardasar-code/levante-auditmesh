using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>Creates a schedule or replaces one an operator has created. Those of the settings file are changed there.</summary>
public sealed record SaveSchedule : ICommand
{
    public static string Name => "schedule.save";

    public required string IdempotencyKey { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required string ScheduleId { get; init; }

    public required RunMode Mode { get; init; }

    public required string Cron { get; init; }

    public required string TimeZone { get; init; }

    public string? Group { get; init; }

    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    /// <summary>Version that was read before. Null: the schedule is new.</summary>
    public long? ExpectedVersion { get; init; }

    public string Subject => $"{Workspace}/{ScheduleId}";

    string? ICommand.Detail => Trail.Label(Mode);

    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.ManageSchedules, Workspace);
}

public sealed record DeleteSchedule(string IdempotencyKey, WorkspaceId Workspace, string ScheduleId, long ExpectedVersion) : ICommand
{
    public static string Name => "schedule.delete";

    public string Subject => $"{Workspace}/{ScheduleId}";

    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.ManageSchedules, Workspace);
}

/// <param name="Next">In UTC. Empty when the expression or the time zone is not valid, or no moment is left.</param>
/// <param name="CronValid">The expression can be read.</param>
/// <param name="TimeZoneValid">The time zone is known.</param>
/// <param name="TooOften">The moments are closer than 15 minutes, so it cannot be saved.</param>
public sealed record SchedulePreview(IReadOnlyList<DateTimeOffset> Next, bool CronValid, bool TimeZoneValid, bool TooOften);

public sealed class ScheduleCommands(CommandExecutor executor, IScheduleStore schedules, ISettingsStore settings, IScheduleRules rules, TimeProvider time)
{
    /// <summary>A mistyped field must not start an audit every second.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(15);

    private const int MaxCron = 120;
    private const int MaxSchedules = 50;

    /// <summary>Two expressions that look alike often differ in the first days only.</summary>
    private const int Looked = 100;

    public SchedulePreview Preview(string cron, string timeZone, int count)
    {
        var zoneValid = timeZone.Length <= MaxCron && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _);
        var cronValid = cron.Length <= MaxCron && rules.IsValidCron(cron);
        if (!zoneValid || !cronValid)
        {
            return new SchedulePreview([], cronValid, zoneValid, TooOften: false);
        }

        var next = rules.ListNext(cron, timeZone, time.GetUtcNow(), Looked);
        return new SchedulePreview([.. next.Take(count)], cronValid, zoneValid, next.Zip(next.Skip(1)).Any(static pair => pair.Second - pair.First < MinInterval));
    }

    public Task<ScheduleState> SaveAsync(AccessContext access, SaveSchedule command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var workspace = await settings.FindAsync(request.Workspace, token) ?? throw new ObjectNotFoundException();
            var old = await schedules.FindAsync(request.Workspace, request.ScheduleId, token);
            Check(request, workspace, old);
            if (old is null && (await schedules.ListAsync(token)).Count(item => item.Workspace == request.Workspace) >= MaxSchedules)
            {
                throw new InvalidCommandException($"A workspace can have {MaxSchedules} schedules.");
            }

            var changed = new Schedule
            {
                Workspace = request.Workspace,
                Id = request.ScheduleId,
                Origin = ScheduleOrigin.Operator,
                Mode = request.Mode,
                Cron = request.Cron,
                TimeZone = request.TimeZone,
                Group = request.Group,
                Repositories = [.. request.Repositories.Distinct()],
                Paused = old?.Paused ?? false,
                Version = (old?.Version ?? 0) + 1,
            };
            await (old is null ? schedules.AddAsync(changed, token) : schedules.UpdateAsync(changed, token));
            return new ScheduleState(changed.Id, changed.Paused, changed.Version);
        },
        ct);

    /// <summary>The audits it has started stay.</summary>
    public Task<ScheduleState> DeleteAsync(AccessContext access, DeleteSchedule command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var schedule = await schedules.FindAsync(request.Workspace, request.ScheduleId, token) ?? throw new ObjectNotFoundException();
            DemandOwn(schedule);
            VersionConflictException.ThrowIfDifferent(request.ExpectedVersion, schedule.Version);
            await schedules.RemoveAsync(schedule, token);
            return new ScheduleState(schedule.Id, schedule.Paused, schedule.Version);
        },
        ct);

    private void Check(SaveSchedule request, WorkspaceSettings workspace, Schedule? old)
    {
        if (old is not null)
        {
            DemandOwn(old);
        }

        VersionConflictException.ThrowIfDifferent(request.ExpectedVersion ?? 0, old?.Version ?? 0);
        if (!WorkspaceId.TryParse(request.ScheduleId, out _))
        {
            throw new InvalidCommandException("The id of a schedule has lowercase letters, digits and hyphens.");
        }

        if (request.Group is not null && (request.Repositories.Count > 0 || workspace.Groups.All(item => item.Id != request.Group)))
        {
            throw new InvalidCommandException("Use either a known group or repositories.");
        }

        if (request.Repositories.Except(workspace.Repositories.Select(static item => item.Id)).Any())
        {
            throw new InvalidCommandException("There is no such repository in the settings.");
        }

        var preview = Preview(request.Cron, request.TimeZone, 1);
        if (preview.Next.Count == 0 || preview.TooOften)
        {
            throw new InvalidCommandException(
                !preview.CronValid ? "Not a Quartz expression. It has six or seven fields and starts with seconds: 0 0 4 * * ?"
                : !preview.TimeZoneValid ? "Unknown time zone. Use a name like Europe/Madrid."
                : preview.TooOften ? $"A schedule can start an audit every {MinInterval.TotalMinutes} minutes at most."
                : "The expression has no moment in the future.");
        }
    }

    private static void DemandOwn(Schedule schedule)
    {
        if (schedule.Origin != ScheduleOrigin.Operator)
        {
            throw new InvalidCommandException("This schedule belongs to the settings file. Change it there. It can be paused here.");
        }
    }
}
