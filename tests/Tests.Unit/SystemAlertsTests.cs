using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Application.Workers;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class SystemAlertsTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    private static readonly SystemView Quiet = new()
    {
        At = Now,
        Schema = new SchemaState(true, "Last", 3),
        Queue = new QueueState(0, 0, 0, 0, null, 0, 0),
        Scheduler = new SchedulerState(1, Now.AddHours(1), false),
        Workers = [],
        Storage = new StorageState(1, 1, SystemAlerts.MinFreeBytes, 0),
        Dependencies = new DependencyState(0, 0, 0),
        Alerts = [],
    };

    public static TheoryData<SystemAlert[], SystemView> States => new()
    {
        { [], Quiet },
        { [SystemAlert.SchemaWrong], Quiet with { Schema = new SchemaState(false, null, 0) } },
        { [], Waiting(running: 0, minutes: 5) },
        { [SystemAlert.QueueStopped], Waiting(running: 0, minutes: 6) },
        { [], Waiting(running: 2, minutes: 119) },
        { [SystemAlert.QueueSlow], Waiting(running: 2, minutes: 121) },
        { [], Quiet with { Workers = [Worker(null, agrees: true), Worker(null, agrees: true)] } },
        { [SystemAlert.WorkerRefused], Quiet with { Workers = [Worker(null, agrees: true), Worker(WorkerProblem.StorageDifferent, agrees: true)] } },
        { [SystemAlert.WorkersDiffer], Quiet with { Workers = [Worker(null, agrees: true), Worker(null, agrees: false)] } },
        { [SystemAlert.SchedulerLate], Quiet with { Scheduler = new SchedulerState(1, Now, true) } },
        { [SystemAlert.RunsBlocked], Quiet with { Queue = Quiet.Queue with { BlockedRuns = 1 } } },
        { [], Quiet with { Queue = Quiet.Queue with { DeferredRuns = 3, Later = 3 } } },
        { [SystemAlert.AgentPaused, SystemAlert.ServerFailing, SystemAlert.DeliveryFailed], Quiet with { Dependencies = new DependencyState(1, 1, 1) } },
        { [SystemAlert.LowSpace, SystemAlert.RetentionLate], Quiet with { Storage = new StorageState(1, 1, SystemAlerts.MinFreeBytes - 1, 1) } },
        { [], Quiet with { Storage = new StorageState(1, 1, null, 0) } },
        { [SystemAlert.LowSpace], Quiet with { Workers = [Worker(null, agrees: true), Worker(null, agrees: true) with { Cache = new SourceCacheState(1, 1, SystemAlerts.MinFreeBytes - 1) }] } },
        { [], Quiet with { Workers = [Worker(null, agrees: true) with { Cache = new SourceCacheState(1, 1, null) }] } },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void Should_Call_A_Person_When_The_Installation_Does_Not_Go_On_By_Itself(SystemAlert[] expected, SystemView state) =>
        Assert.Equal(expected, SystemAlerts.Find(state));

    private static WorkerView Worker(WorkerProblem? problem, bool agrees) => new("machine/1", "1.0.0", 2, Now, problem, agrees, null);

    private static SystemView Waiting(int running, int minutes) => Quiet with { Queue = new QueueState(1, 0, running, 0, Now.AddMinutes(-minutes), 0, 0) };
}
