using System.Text.Json;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Publishing;

namespace Levante.AuditMesh.Application.Publishing;

/// <summary>
/// Sends one approved issue. An attempt can end without an answer although the tracker has written the issue, so every attempt looks for
/// the marker first and creates only when there is none.
/// </summary>
public sealed class PublicationSender(
    IPublicationStore store, ISettingsStore settings, IFindingStore findings, IEnumerable<IIssuePublisher> publishers, TimeProvider time)
{
    /// <returns>Null: there was nothing to send.</returns>
    public async Task<Delivery?> SendNextAsync(CancellationToken ct)
    {
        if (await store.ClaimAsync(OutboxPolicy.Lease, ct) is not { } delivery)
        {
            return null;
        }

        var (result, issue) = await SendAsync(delivery, ct);
        return await store.FinishAsync(result, issue, ct) ? result : delivery;
    }

    private async Task<(Delivery Result, ExternalIssue? Issue)> SendAsync(Delivery delivery, CancellationToken ct)
    {
        var target = (await settings.FindAsync(delivery.Workspace, ct))?.PublishTargets.FirstOrDefault(item => item.Id == delivery.Target);
        var publisher = target is null ? null : publishers.FirstOrDefault(item => item.Kind == target.Kind);
        var finding = await findings.FindAsync(delivery.Workspace, delivery.FindingId, ct);
        if (finding?.Version != delivery.FindingVersion)
        {
            return (End(DeliveryStatus.Superseded, "The finding has changed after the approval."), null);
        }

        if (target is not { Enabled: true } || publisher is null || publisher.Describe(target) != delivery.Destination || !finding.Repositories.All(target.Repositories.Contains))
        {
            return (End(DeliveryStatus.Blocked, "The target is switched off in the settings or has changed after the approval."), null);
        }

        var content = JsonSerializer.Deserialize<IssueContent>(delivery.Content, AuditMeshJson.Options)!;
        var known = (await store.ListIssuesAsync(delivery.Workspace, delivery.FindingId, ct)).FirstOrDefault(item => item.Destination == delivery.Destination);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(OutboxPolicy.Timeout);
        try
        {
            var id = known is { Missing: false } ? known.ExternalId : (await publisher.FindAsync(target, delivery.FindingId, timeout.Token))?.Id;
            var written = id is null ? await publisher.CreateAsync(target, content, timeout.Token) : await publisher.UpdateAsync(target, id, content, timeout.Token);
            var issue = new ExternalIssue
            {
                Workspace = delivery.Workspace,
                Destination = delivery.Destination,
                FindingId = delivery.FindingId,
                ExternalId = written.Id,
                Url = written.Url,
                ContentHash = content.Hash,
                Closed = written.Closed,
                UpdatedAt = time.GetUtcNow(),
                CheckedAt = time.GetUtcNow(),
            };
            return (End(DeliveryStatus.Sent, written.LabelsMissing ? "The issue is written, but the tracker did not take the labels. The credential has no right to set them." : null), issue);
        }
        catch (PublishException exception) when (exception.Failure == PublishFailure.Limited)
        {
            // Waiting is not a failure. The attempt is given back.
            return (Later(exception.Message, exception.RetryAfter ?? OutboxPolicy.Backoff(delivery.Attempts)) with { Attempts = delivery.Attempts - 1 }, null);
        }
        catch (PublishException exception) when (exception.Failure == PublishFailure.Missing && known is not null)
        {
            // The next plan shows the finding as a new issue.
            return (End(DeliveryStatus.Blocked, exception.Message), known with { Missing = true, CheckedAt = time.GetUtcNow() });
        }
        catch (PublishException exception)
        {
            return (exception.Failure switch
            {
                PublishFailure.Refused or PublishFailure.Missing => End(DeliveryStatus.Blocked, exception.Message),
                PublishFailure.Invalid => End(DeliveryStatus.Failed, exception.Message),
                _ => Again(exception.Message),
            }, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (Again("The tracker did not answer in time."), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The type is enough: a text could repeat an address or an answer.
            return (Again($"Unexpected error: {exception.GetType().Name}."), null);
        }

        Delivery End(DeliveryStatus status, string? reason) => delivery with { Status = status, Reason = reason, FinishedAt = time.GetUtcNow(), LeaseExpiresAt = null };

        Delivery Later(string reason, TimeSpan pause) => delivery with
        {
            Status = DeliveryStatus.Pending,
            Reason = reason,
            LeaseExpiresAt = null,
            AvailableAt = time.GetUtcNow() + OutboxPolicy.Limit(pause),
        };

        Delivery Again(string reason) => delivery.Attempts >= OutboxPolicy.MaxAttempts ? End(DeliveryStatus.Failed, reason) : Later(reason, OutboxPolicy.Backoff(delivery.Attempts));
    }
}
