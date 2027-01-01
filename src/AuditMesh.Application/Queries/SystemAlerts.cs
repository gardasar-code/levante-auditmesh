namespace Levante.AuditMesh.Application.Queries;

/// <summary>A closed list: it is a label of a metric and a key of a text in the portal and in the documentation.</summary>
public enum SystemAlert
{
    /// <summary>The database does not fit this version.</summary>
    SchemaWrong,

    /// <summary>Work waits, and nobody does any.</summary>
    QueueStopped,

    /// <summary>Work is done, but the first task waits too long.</summary>
    QueueSlow,

    /// <summary>A process runs and may not take work.</summary>
    WorkerRefused,

    /// <summary>Processes have different versions or different common limits.</summary>
    WorkersDiffer,

    /// <summary>A planned moment passed without a start.</summary>
    SchedulerLate,

    /// <summary>Audits wait for an operator.</summary>
    RunsBlocked,

    /// <summary>Calls of a provider are held back.</summary>
    AgentPaused,

    /// <summary>An external server gives no answers.</summary>
    ServerFailing,

    /// <summary>Messages or approved issues could not be sent.</summary>
    DeliveryFailed,

    /// <summary>A disk with evidence or with copies of repositories is almost full.</summary>
    LowSpace,

    /// <summary>Files are kept longer than they should be.</summary>
    RetentionLate,
}

public static class SystemAlerts
{
    public const long MinFreeBytes = 2_000_000_000;

    public static readonly TimeSpan StoppedAfter = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan SlowAfter = TimeSpan.FromHours(2);

    public static IEnumerable<SystemAlert> Find(SystemView view)
    {
        var waiting = view.At - view.Queue.OldestWaitingAt;
        (SystemAlert Alert, bool Holds)[] rules =
        [
            (SystemAlert.SchemaWrong, !view.Schema.Current),
            (SystemAlert.QueueStopped, waiting > StoppedAfter && view.Queue.Running == 0),
            (SystemAlert.QueueSlow, waiting > SlowAfter && view.Queue.Running > 0),
            (SystemAlert.WorkerRefused, view.Workers.Any(static item => item.Problem is not null)),
            (SystemAlert.WorkersDiffer, view.Workers.Any(static item => !item.Agrees)),
            (SystemAlert.SchedulerLate, view.Scheduler.Late),
            (SystemAlert.RunsBlocked, view.Queue.BlockedRuns > 0),
            (SystemAlert.AgentPaused, view.Dependencies.PausedAgents > 0),
            (SystemAlert.ServerFailing, view.Dependencies.FailingServers > 0),
            (SystemAlert.DeliveryFailed, view.Dependencies.StuckDeliveries > 0),
            (SystemAlert.LowSpace, view.Storage.FreeBytes < MinFreeBytes || view.Workers.Any(static item => item.Cache?.FreeBytes < MinFreeBytes)),
            (SystemAlert.RetentionLate, view.Storage.Overdue > 0),
        ];
        return rules.Where(static item => item.Holds).Select(static item => item.Alert);
    }
}
