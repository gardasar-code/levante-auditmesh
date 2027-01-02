using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Workspaces;
using Quartz;

namespace Levante.AuditMesh.Host.Background;

/// <summary>
/// Keeps the triggers of Quartz equal to the active schedules. A paused schedule has no trigger, so the time of the pause is not made up
/// for later. After a downtime every schedule gets one run at most.
/// </summary>
internal sealed partial class SchedulerService(
    ISchedulerFactory factory, IServiceScopeFactory scopes, StartupGate gate, WorkerService process, ILogger<SchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan SyncDelay = TimeSpan.FromSeconds(5);

    /// <summary>A start that is only slow is not a missed one.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(5);

    private const int MaxMissed = 10_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gate.WaitAsync(stoppingToken);
        IScheduler? scheduler = null;
        var started = false;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (process.MayWork)
                    {
                        scheduler ??= await factory.GetScheduler(stoppingToken);
                        await SyncAsync(scheduler, stoppingToken);
                        if (!started)
                        {
                            await scheduler.Start(stoppingToken);
                            started = true;
                        }
                    }
                    else if (started)
                    {
                        // With a wrong clock it would take the others for dead.
                        await scheduler!.Standby(stoppingToken);
                        started = false;
                    }
                }
                catch (ObjectAlreadyExistsException)
                {
                    // Another process added the same schedule at this moment. The next look finds it.
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogFailed(exception);
                }

                await Task.Delay(SyncDelay, stoppingToken);
            }
        }
        finally
        {
            if (scheduler is not null)
            {
                await scheduler.Shutdown(waitForJobsToComplete: true, CancellationToken.None);
            }
        }
    }

    public async Task SyncAsync(IScheduler scheduler, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var schedules = scope.ServiceProvider.GetRequiredService<IScheduleStore>();
        var wanted = (await schedules.ListAsync(ct))
            .Where(static item => item is { Active: true, Paused: false })
            .ToDictionary(static item => new TriggerKey(item.Id, item.Workspace.Value));
        foreach (var key in await scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.AnyGroup(), ct))
        {
            if (!wanted.ContainsKey(key))
            {
                await scheduler.UnscheduleJob(key, ct);
            }
        }

        foreach (var (key, item) in wanted)
        {
            var current = await scheduler.GetTrigger(key, ct) as ICronTrigger;
            if (current?.CronExpressionString == item.Cron && current.TimeZone.Id == item.TimeZone)
            {
                // Quartz makes one start out of all of them and forgets how many there were.
                if (current.NextFireTimeUtc is { } first && first < DateTimeOffset.UtcNow - Late)
                {
                    List<DateTimeOffset> passed = [first, .. scope.ServiceProvider.GetRequiredService<IScheduleRules>().ListNext(item.Cron, item.TimeZone, first, MaxMissed).TakeWhile(static moment => moment < DateTimeOffset.UtcNow)];
                    await schedules.MarkMissedAsync(item.Workspace, item.Id, passed[^1], passed.Count, MissedReason.NotRunning, ct);
                }

                continue;
            }

            var trigger = TriggerBuilder.Create()
                .WithIdentity(key)
                .ForJob(key.Name, key.Group)
                .WithCronSchedule(item.Cron, cron => cron
                    .InTimeZone(TimeZoneInfo.FindSystemTimeZoneById(item.TimeZone))
                    .WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed))
                .Build();
            if (current is null)
            {
                var job = JobBuilder.Create<ScheduledRunJob>().WithIdentity(key.Name, key.Group).Build();
                await scheduler.ScheduleJob(job, trigger, cancellationToken: ct);
            }
            else
            {
                await scheduler.RescheduleJob(key, trigger, ct);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "The scheduler does not work, trying again")]
    private partial void LogFailed(Exception exception);
}

/// <summary>Only asks for a run and returns (ADR-004).</summary>
internal sealed partial class ScheduledRunJob(RunCommands commands, IScheduleStore schedules, ILogger<ScheduledRunJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var workspace = WorkspaceId.Parse(context.JobDetail.Key.Group);
        var planned = context.ScheduledFireTimeUtc ?? context.FireTimeUtc;
        try
        {
            await commands.StartScheduledAsync(workspace, context.JobDetail.Key.Name, planned, cancellationToken);
        }
        catch (QueueFullException exception)
        {
            LogSkipped(context.JobDetail.Key.Group, context.JobDetail.Key.Name, exception.Message);
            await schedules.MarkMissedAsync(workspace, context.JobDetail.Key.Name, planned, 1, MissedReason.QueueFull, cancellationToken);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Workspace {Workspace}: the schedule {Schedule} was skipped. {Reason}")]
    private partial void LogSkipped(string workspace, string schedule, string reason);
}
