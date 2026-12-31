using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>State of the installation in numbers, without names, texts of errors and addresses.</summary>
public sealed record SystemView
{
    public required DateTimeOffset At { get; init; }

    public required SchemaState Schema { get; init; }

    public required QueueState Queue { get; init; }

    public required SchedulerState Scheduler { get; init; }

    public required StorageState Storage { get; init; }

    public required DependencyState Dependencies { get; init; }

    /// <summary>What needs a person now.</summary>
    public required IReadOnlyList<SystemAlert> Alerts { get; init; }
}

/// <param name="Current">The database is exactly as this version expects it.</param>
/// <param name="Last">Name of the last migration.</param>
/// <param name="Applied">Number of migrations.</param>
public sealed record SchemaState(bool Current, string? Last, int Applied);

/// <param name="Waiting">Tasks that can start now.</param>
/// <param name="Later">Tasks that wait for a moment, for example after a failure.</param>
/// <param name="Running">Tasks of living workers.</param>
/// <param name="Lost">Tasks whose worker does not answer. Another one takes them.</param>
/// <param name="OldestWaitingAt">Since when the first task could have started.</param>
/// <param name="BlockedRuns">Audits that need an operator.</param>
/// <param name="DeferredRuns">Audits that go on by themselves.</param>
public sealed record QueueState(int Waiting, int Later, int Running, int Lost, DateTimeOffset? OldestWaitingAt, int BlockedRuns, int DeferredRuns);

/// <param name="Triggers">Schedules that are active and not paused.</param>
/// <param name="NextAt">The next planned moment.</param>
/// <param name="Late">The planned moment has passed, and nothing was started: the scheduler does not work.</param>
public sealed record SchedulerState(int Triggers, DateTimeOffset? NextAt, bool Late);

/// <param name="Artifacts">Evidence files and reports.</param>
/// <param name="Bytes">Their size.</param>
/// <param name="FreeBytes">Free space where they are. Null: not known.</param>
/// <param name="Overdue">Files that should have been removed more than two days ago.</param>
public sealed record StorageState(int Artifacts, long Bytes, long? FreeBytes, int Overdue);

/// <param name="PausedAgents">Providers whose calls are held back.</param>
/// <param name="FailingServers">External servers that were asked in the last day and never answered.</param>
/// <param name="StuckDeliveries">Messages and approved issues of the last day that need a person.</param>
public sealed record DependencyState(int PausedAgents, int FailingServers, int StuckDeliveries);

/// <param name="Actor">Name of the caller, or part of it.</param>
/// <param name="Command">The exact name, for example run.start.</param>
/// <param name="Channel">Where it came from.</param>
/// <param name="Outcome">Whether it was allowed.</param>
public sealed record TrailFilter(string? Actor = null, string? Command = null, AccessChannel? Channel = null, AuditOutcome? Outcome = null);

public sealed record TrailEntry(long Id, DateTimeOffset At, string Actor, AccessChannel Channel, string Command, string Subject, AuditOutcome Outcome);

public interface ISystemReader
{
    Task<SchemaState> GetSchemaAsync(CancellationToken ct);

    Task<QueueState> GetQueueAsync(DateTimeOffset now, CancellationToken ct);

    /// <returns>Number of triggers and the earliest planned moment.</returns>
    Task<(int Triggers, DateTimeOffset? NextAt)> GetTriggersAsync(CancellationToken ct);

    /// <returns>Number and size of the files that exist.</returns>
    Task<(int Count, long Bytes)> MeasureArtifactsAsync(CancellationToken ct);

    Task<DependencyState> GetDependenciesAsync(DateTimeOffset since, CancellationToken ct);

    Task<IReadOnlyDictionary<RunStatus, int>> CountRunsAsync(CancellationToken ct);

    Task<IReadOnlyDictionary<FindingStatus, int>> CountFindingsAsync(CancellationToken ct);

    /// <summary>The newest first. Entries of the given workspaces and of the installation.</summary>
    Task<IReadOnlyList<TrailEntry>> ListTrailAsync(IReadOnlyCollection<WorkspaceId> workspaces, TrailFilter filter, PageRequest page, CancellationToken ct);
}

/// <summary>Reads the state for the installation itself: metrics, alerts and, after a check of the access, the portal.</summary>
public sealed class SystemMonitor(ISystemReader reader, IRetentionStore retention, IArtifactFiles files, TimeProvider time)
{
    /// <summary>The scheduler looks for changes every few seconds.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(1);

    private const int MaxOverdue = 1000;

    public async Task<SystemView> ReadAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var (triggers, next) = await reader.GetTriggersAsync(ct);
        var (count, bytes) = await reader.MeasureArtifactsAsync(ct);
        var overdue = await retention.ListExpiredAsync(now - TimeSpan.FromDays(2), MaxOverdue, ct);
        var view = new SystemView
        {
            At = now,
            Schema = await reader.GetSchemaAsync(ct),
            Queue = await reader.GetQueueAsync(now, ct),
            Scheduler = new SchedulerState(triggers, next, next < now - Tolerance),
            Storage = new StorageState(count, bytes, files.MeasureFreeSpace(), overdue.Count),
            Dependencies = await reader.GetDependenciesAsync(now - TimeSpan.FromDays(1), ct),
            Alerts = [],
        };
        return view with { Alerts = [.. SystemAlerts.Find(view)] };
    }
}

/// <summary>For administrators only.</summary>
public sealed class SystemQueries(ISystemReader reader, SystemMonitor monitor)
{
    public Task<SystemView> GetAsync(AccessContext access, CancellationToken ct)
    {
        access.DemandInstallation(AccessRight.Administer);
        return monitor.ReadAsync(ct);
    }

    /// <summary>Only workspaces the caller has as a whole: a subject can name a repository outside a smaller grant.</summary>
    public async Task<Page<TrailEntry>> ListTrailAsync(AccessContext access, TrailFilter filter, PageRequest page, CancellationToken ct)
    {
        access.DemandInstallation(AccessRight.Administer);
        if (filter.Actor?.Length > FindingFilter.MaxText || filter.Command?.Length > FindingFilter.MaxText)
        {
            throw new InvalidCommandException($"A filter has {FindingFilter.MaxText} characters at most.");
        }

        var workspaces = access.Grants.Where(static grant => grant.Repositories is null).Select(static grant => grant.Workspace).ToHashSet();
        return page.Cut(await reader.ListTrailAsync(workspaces, filter, page, ct), static item => item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
