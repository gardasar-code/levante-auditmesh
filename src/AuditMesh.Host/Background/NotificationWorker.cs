using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Runs;

namespace Levante.AuditMesh.Host.Background;

/// <summary>Writes the messages that are missing and sends them, one after another.</summary>
internal sealed partial class NotificationWorker(IServiceScopeFactory scopes, QueueOptions options, StartupGate gate, WorkerService process, ILogger<NotificationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(10);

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
            try
            {
                if (process.MayWork)
                {
                    await using (var scope = scopes.CreateAsyncScope())
                    {
                        await scope.ServiceProvider.GetRequiredService<NotificationSender>().CollectAsync(stoppingToken);
                    }

                    while (await SendNextAsync(stoppingToken))
                    {
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogFailed(exception);
            }

            await Task.Delay(PollDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<bool> SendNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<NotificationSender>().SendNextAsync(ct) is not { } sent)
        {
            return false;
        }

        LogDone(sent.Id, sent.Target, sent.Event.ToString(), sent.Attempts, sent.Status.ToString());
        return true;
    }

    [LoggerMessage(LogLevel.Information, "Message {MessageId} to {Target}, {Event}, attempt {Attempt}: {Status}")]
    private partial void LogDone(Guid messageId, string target, string @event, int attempt, string status);

    [LoggerMessage(LogLevel.Error, "Messages cannot be sent, trying again")]
    private partial void LogFailed(Exception exception);
}
