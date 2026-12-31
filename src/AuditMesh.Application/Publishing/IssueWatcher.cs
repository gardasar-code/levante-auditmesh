using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Application.Publishing;

/// <summary>
/// Looks from time to time what has become of the published issues. It only reads: what a person did in the tracker never changes a finding.
/// </summary>
public sealed class IssueWatcher(IPublicationStore store, ISettingsStore settings, IEnumerable<IIssuePublisher> publishers, TimeProvider time)
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    /// <summary>Looks at one issue.</summary>
    /// <returns>Null: none has to be looked at now. Otherwise the place in the tracker, and what went wrong.</returns>
    public async Task<(string Destination, string? Problem)?> CheckNextAsync(CancellationToken ct)
    {
        foreach (var workspace in await settings.ListCurrentAsync(ct))
        {
            foreach (var target in workspace.PublishTargets.Where(static item => item.Enabled))
            {
                var publisher = publishers.First(item => item.Kind == target.Kind);
                var destination = publisher.Describe(target);
                if (await store.FindUncheckedAsync(workspace.Id, destination, time.GetUtcNow() - Interval, ct) is not { } issue)
                {
                    continue;
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(OutboxPolicy.Timeout);
                try
                {
                    var found = await publisher.GetAsync(target, issue.ExternalId, timeout.Token);
                    await store.SaveCheckAsync(issue with { Closed = found?.Closed ?? issue.Closed, Missing = found is null, CheckedAt = time.GetUtcNow() }, ct);
                    return (destination, null);
                }
                catch (Exception exception) when (exception is PublishException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    // The other issues of the place would fail in the same way.
                    await store.PostponeChecksAsync(workspace.Id, destination, time.GetUtcNow(), ct);
                    return (destination, exception is PublishException ? exception.Message : "The tracker did not answer in time.");
                }
            }
        }

        return null;
    }
}
