using System.Diagnostics;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

public sealed record QueueOptions
{
    /// <summary>Tasks executed at the same time by one process.</summary>
    public int Workers { get; init; } = 2;

    /// <summary>Tasks that use an agent, in all processes together.</summary>
    public int AgentLimit { get; init; } = 2;

    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan TaskTimeout { get; init; } = TimeSpan.FromMinutes(20);

    public TimeSpan PollDelay { get; init; } = TimeSpan.FromSeconds(1);
}

/// <summary>Executes one task: keeps the lease, limits the time and turns an unexpected error into a retry.</summary>
public sealed class QueueProcessor(ITaskQueue queue, ITaskLease lease, IEnumerable<IStageHandler> handlers, QueueOptions options)
{
    /// <returns>The outcome, or null when there was nothing to do or the task was lost.</returns>
    public async Task<(ClaimedTask Task, TaskOutcome? Outcome)?> ProcessNextAsync(string worker, CancellationToken ct)
    {
        if (await queue.ClaimAsync(worker, options.Lease, options.AgentLimit, ct) is not { } claimed)
        {
            return null;
        }

        // Not before: an empty queue is asked every second.
        using var activity = AuditTelemetry.StartTask(claimed);
        var started = Stopwatch.GetTimestamp();
        string? error = null;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        work.CancelAfter(options.TaskTimeout);
        using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = KeepAsync(claimed.Task, work, heartbeatStop.Token);

        TaskOutcome outcome;
        try
        {
            var handler = handlers.FirstOrDefault(item => item.Stage == claimed.Task.Stage);
            outcome = handler is null
                ? new TaskOutcome.Failed($"No handler for the stage {claimed.Task.Stage}.")
                : await handler.ExecuteAsync(claimed, work.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            outcome = new TaskOutcome.Retry("The time limit of the task is over.", Backoff(claimed.Task));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The type is enough for a report. The text can hold parts of analyzed code.
            error = exception.GetType().Name;
            outcome = new TaskOutcome.Retry($"Unexpected error: {error}.", Backoff(claimed.Task));
        }
        finally
        {
            await heartbeatStop.CancelAsync();
        }

        var state = await heartbeat;
        outcome = state == LeaseState.CancelRequested ? new TaskOutcome.Cancelled() : outcome;
        var kept = state != LeaseState.Lost && await queue.FinishAsync(claimed.Task, outcome, ct);
        AuditTelemetry.EndTask(activity, claimed.Task.Stage, kept ? outcome : null, error, Stopwatch.GetElapsedTime(started));
        return (claimed, kept ? outcome : null);
    }

    /// <summary>5, 20, 80 seconds and so on up to ten minutes, with a random part so that workers do not come back together.</summary>
    public static TimeSpan Backoff(AuditTask task) => TimeSpan.FromSeconds(
        Math.Min(600, 5 * Math.Pow(4, Math.Max(0, task.Attempts - 1))) * (0.8 + (Random.Shared.NextDouble() * 0.4)));

    private async Task<LeaseState> KeepAsync(AuditTask task, CancellationTokenSource work, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(options.Lease / 3, stop);
                var state = await lease.RenewAsync(task, options.Lease, stop);
                if (state != LeaseState.Held)
                {
                    await work.CancelAsync();
                    return state;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return LeaseState.Held;
        }
    }
}

/// <summary>Renews a lease on a connection of its own: the connection of the task is busy with its work.</summary>
public interface ITaskLease
{
    Task<LeaseState> RenewAsync(AuditTask task, TimeSpan lease, CancellationToken ct);
}
