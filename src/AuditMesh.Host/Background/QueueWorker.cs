using Levante.AuditMesh.Application.Runs;

namespace Levante.AuditMesh.Host.Background;

/// <summary>Takes tasks from the queue. Every task has its own scope and database connection.</summary>
internal sealed partial class QueueWorker(
    IServiceScopeFactory scopes, QueueOptions options, StartupGate gate, WorkerService process, ILogger<QueueWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gate.WaitAsync(stoppingToken);
        await Task.WhenAll(Enumerable.Range(1, options.Workers).Select(number =>
            RunAsync($"{WorkerService.Name}/{number}", stoppingToken)));
    }

    private async Task RunAsync(string worker, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var busy = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (process.MayWork && await scope.ServiceProvider.GetRequiredService<QueueProcessor>().ProcessNextAsync(worker, ct) is { } done)
                {
                    busy = true;
                    LogDone(done.Task.Run.Id, done.Task.Task.Stage.ToString(), done.Task.Task.Attempts, done.Outcome?.GetType().Name ?? "Lost");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // The task stays leased and returns to the queue when the lease ends.
                LogFailed(exception);
            }

            if (!busy)
            {
                await Task.Delay(options.PollDelay, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    [LoggerMessage(LogLevel.Information, "Run {RunId}: {Stage}, attempt {Attempt}: {Outcome}")]
    private partial void LogDone(Guid runId, string stage, int attempt, string outcome);

    [LoggerMessage(LogLevel.Error, "The queue does not work, trying again")]
    private partial void LogFailed(Exception exception);
}
