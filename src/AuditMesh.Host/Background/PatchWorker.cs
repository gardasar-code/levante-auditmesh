using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Runs;

namespace Levante.AuditMesh.Host.Background;

/// <summary>Publishes and withdraws approved repairs, one after another.</summary>
internal sealed partial class PatchWorker(IServiceScopeFactory scopes, QueueOptions options, StartupGate gate, WorkerService process, ILogger<PatchWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A Host without workers only answers requests.
        if (options.Workers == 0)
        {
            return;
        }

        await gate.WaitAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var busy = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (process.MayWork && await scope.ServiceProvider.GetRequiredService<PatchSender>().SendNextAsync(stoppingToken) is { } patch)
                {
                    busy = true;
                    LogDone(patch.Id, patch.FindingId, patch.Attempts, patch.Status.ToString());
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // The patch stays with this worker until its time is over.
                LogFailed(exception);
            }

            if (!busy)
            {
                await Task.Delay(PollDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    [LoggerMessage(LogLevel.Information, "Patch {PatchId}, finding {FindingId}, attempt {Attempt}: {Status}")]
    private partial void LogDone(Guid patchId, Guid findingId, int attempt, string status);

    [LoggerMessage(LogLevel.Error, "Repairs cannot be published, trying again")]
    private partial void LogFailed(Exception exception);
}
