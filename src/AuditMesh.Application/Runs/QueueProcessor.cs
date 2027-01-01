using System.Data.Common;
using System.Diagnostics;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>
/// Executes one task: keeps the lease, limits the time and turns an unexpected error into a retry. An answer of an agent was paid for, so a
/// short failure of the database does not throw it away.
/// </summary>
public sealed class QueueProcessor(ITaskQueue queue, ITaskLease lease, IEnumerable<IStageHandler> handlers, QueueOptions options)
{
    private const int StoreAttempts = 4;

    /// <returns>The outcome, or null when there was nothing to do or the task was lost.</returns>
    public async Task<(ClaimedTask Task, TaskOutcome? Outcome)?> ProcessNextAsync(string worker, CancellationToken ct)
    {
        if (await queue.ClaimAsync(worker, options.Lease, new ClaimLimits(options.AgentLimit, options.WorkspaceLimit), ct) is not { } claimed)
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
        var kept = false;
        if (state != LeaseState.Lost)
        {
            (outcome, kept, var problem) = await StoreAsync(claimed.Task, outcome, ct);
            error ??= problem;
        }

        AuditTelemetry.EndTask(activity, claimed.Task.Stage, kept ? outcome : null, error, Stopwatch.GetElapsedTime(started));
        return (claimed, kept ? outcome : null);
    }

    /// <summary>5, 20, 80 seconds and so on up to ten minutes, with a random part so that workers do not come back together.</summary>
    public static TimeSpan Backoff(AuditTask task) => TimeSpan.FromSeconds(
        Math.Min(600, 5 * Math.Pow(4, Math.Max(0, task.Attempts - 1))) * (0.8 + (Random.Shared.NextDouble() * 0.4)));

    /// <summary>Stores the outcome. When that is impossible, the task at least says so and waits for its next attempt.</summary>
    private async Task<(TaskOutcome Outcome, bool Kept, string? Error)> StoreAsync(AuditTask task, TaskOutcome outcome, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return (outcome, await queue.FinishAsync(task, outcome, ct), null);
            }
            catch (Exception exception) when (attempt < StoreAttempts && IsTransient(exception))
            {
                // Nobody renews the lease now, so these waits stay far below it.
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && outcome is TaskOutcome.Completed)
            {
                var error = exception.GetType().Name;
                outcome = new TaskOutcome.Retry($"The result could not be stored: {error}.", Backoff(task));
                return (outcome, await queue.FinishAsync(task, outcome, ct), error);
            }
        }
    }

    private static bool IsTransient(Exception? exception) => exception is not null && (exception is DbException { IsTransient: true } || IsTransient(exception.InnerException));

    /// <summary>A failed renewal is tried again while the lease is valid. After that another worker may have the task.</summary>
    private async Task<LeaseState> KeepAsync(AuditTask task, CancellationTokenSource work, CancellationToken stop)
    {
        var renewed = Stopwatch.GetTimestamp();
        var wait = options.Lease / 3;
        try
        {
            while (true)
            {
                await Task.Delay(wait, stop);
                LeaseState state;
                try
                {
                    var asked = Stopwatch.GetTimestamp();
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    limit.CancelAfter(Left());
                    state = await lease.RenewAsync(task, options.Lease, limit.Token);
                    (renewed, wait) = (asked, options.Lease / 3);
                }
                catch (Exception) when (!stop.IsCancellationRequested)
                {
                    wait = options.Lease / 12;
                    state = Left() > wait ? LeaseState.Held : LeaseState.Lost;
                }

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

        TimeSpan Left() => options.Lease - Stopwatch.GetElapsedTime(renewed) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }
}

/// <summary>Renews a lease on a connection of its own: the connection of the task is busy with its work.</summary>
public interface ITaskLease
{
    Task<LeaseState> RenewAsync(AuditTask task, TimeSpan lease, CancellationToken ct);
}
