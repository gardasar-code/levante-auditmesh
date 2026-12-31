using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Runs;

namespace Levante.AuditMesh.Host.Background;

/// <summary>Sends approved issues, one after another. Between them it looks at the published ones.</summary>
internal sealed partial class PublicationWorker(IServiceScopeFactory scopes, QueueOptions options, StartupGate gate, WorkerService process, ILogger<PublicationWorker> logger) : BackgroundService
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
                if (!process.MayWork)
                {
                    // Not now.
                }
                else if (await scope.ServiceProvider.GetRequiredService<PublicationSender>().SendNextAsync(stoppingToken) is { } delivery)
                {
                    busy = true;
                    LogDone(delivery.PublicationId, delivery.FindingId, delivery.Attempts, delivery.Status.ToString());
                }
                else if (await scope.ServiceProvider.GetRequiredService<IssueWatcher>().CheckNextAsync(stoppingToken) is (var destination, { } problem))
                {
                    LogNotChecked(destination, problem);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // The delivery stays with this worker until its time is over.
                LogFailed(exception);
            }

            if (!busy)
            {
                await Task.Delay(PollDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    [LoggerMessage(LogLevel.Information, "Publication {PublicationId}, finding {FindingId}, attempt {Attempt}: {Status}")]
    private partial void LogDone(Guid publicationId, Guid findingId, int attempt, string status);

    [LoggerMessage(LogLevel.Warning, "The state of the issues in {Destination} is unknown: {Problem}")]
    private partial void LogNotChecked(string destination, string problem);

    [LoggerMessage(LogLevel.Error, "The outbox does not work, trying again")]
    private partial void LogFailed(Exception exception);
}
