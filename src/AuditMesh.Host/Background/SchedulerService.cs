using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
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
        var wanted = (await scope.ServiceProvider.GetRequiredService<IScheduleStore>().ListAsync(ct))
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
internal sealed partial class ScheduledRunJob(RunCommands commands, ILogger<ScheduledRunJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        try
        {
            await commands.StartScheduledAsync(
                WorkspaceId.Parse(context.JobDetail.Key.Group), context.JobDetail.Key.Name, context.ScheduledFireTimeUtc ?? context.FireTimeUtc, cancellationToken);
        }
        catch (QueueFullException exception)
        {
            LogSkipped(context.JobDetail.Key.Group, context.JobDetail.Key.Name, exception.Message);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Workspace {Workspace}: the schedule {Schedule} was skipped. {Reason}")]
    private partial void LogSkipped(string workspace, string schedule, string reason);
}
