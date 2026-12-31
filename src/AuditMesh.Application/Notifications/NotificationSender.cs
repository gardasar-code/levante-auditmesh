using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Notifications;

/// <summary>
/// Tells other systems what has happened (ADR-030). The messages follow from the state in the database, so none is lost when the process
/// stops between a change and its message.
/// </summary>
public sealed class NotificationSender(
    INotificationStore store, ISettingsStore settings, IAuditReader reader, INotificationChannel channel, PortalAddress portal, TimeProvider time)
{
    /// <summary>After a longer stop only the last days are told.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(3);

    /// <summary>Writes the messages that are missing.</summary>
    /// <returns>How many are new.</returns>
    public Task<int> CollectAsync(CancellationToken ct) => store.CollectAsync(
        async token =>
        {
            var now = time.GetUtcNow();
            var targets = (await settings.ListCurrentAsync(token)).SelectMany(static workspace => workspace.Notifications.Where(static item => item.Enabled).Select(item => (workspace.Id, Target: item))).ToList();
            var since = (await store.KeepTargetsAsync([.. targets.Select(static item => (item.Id, item.Target.Id))], now, token))
                .ToDictionary(static item => (item.Workspace, item.Id), static item => item.Since);
            List<Notification> created = [];
            foreach (var (workspace, target) in targets)
            {
                var start = since[(workspace, target.Id)];
                var scope = new NotificationScope(workspace, target, start < now - MaxAge ? now - MaxAge : start);
                foreach (var kind in target.Events.Distinct())
                {
                    created.AddRange((await WriteAsync(scope, kind, token)).Select((item, index) => new Notification
                    {
                        Id = Guid.CreateVersion7(now.AddMilliseconds(created.Count + index)),
                        Workspace = workspace,
                        Target = target.Id,
                        Event = kind,
                        SubjectId = item.Id,
                        SubjectVersion = item.Version,
                        Content = item.Content,
                        AvailableAt = now,
                        CreatedAt = now,
                    }));
                }
            }

            await store.AddAsync(created, token);
            return created.Count;
        },
        ct);

    /// <returns>Null: there was nothing to send.</returns>
    public async Task<Notification?> SendNextAsync(CancellationToken ct)
    {
        if (await store.ClaimAsync(OutboxPolicy.Lease, ct) is not { } notification)
        {
            return null;
        }

        var result = await SendAsync(notification, ct);
        return await store.FinishAsync(result, ct) ? result : notification;
    }

    /// <summary>For callers with the whole workspace.</summary>
    public async Task<Page<NotificationView>> ListAsync(AccessContext access, WorkspaceId workspace, PageRequest page, CancellationToken ct)
    {
        access.DemandWholeWorkspace(AccessRight.Read, workspace);
        return page.Cut(await store.ListAsync(workspace, page, ct), static item => item.Id.ToString()).Select(NotificationView.From);
    }

    private async Task<IReadOnlyList<(Guid Id, long Version, string Content)>> WriteAsync(NotificationScope scope, NotificationEvent kind, CancellationToken ct)
    {
        List<(Guid, long, string)> texts = [];
        switch (kind)
        {
            case NotificationEvent.AuditFinished:
                foreach (var run in await store.ListRunsAsync(scope, kind, [RunStatus.Succeeded, RunStatus.Partial], ct))
                {
                    texts.Add((run.Id, run.Version, NotificationText.Finished(
                        run, await reader.ListRunFindingsAsync(run.Id, ct), await reader.CountCandidatesAsync(run.Id, ct), portal.Url)));
                }

                break;
            case NotificationEvent.AuditStuck:
                texts.AddRange((await store.ListRunsAsync(scope, kind, [RunStatus.Failed, RunStatus.Blocked], ct)).Select(run => (run.Id, run.Version, NotificationText.Stuck(run, portal.Url))));
                break;
            case NotificationEvent.ApprovalWaiting:
                texts.AddRange((await store.ListApprovalsAsync(scope, ct)).Select(item => (item.Id, 0L, NotificationText.Waiting(item, portal.Url))));
                break;
            case NotificationEvent.DeliveryStuck:
                texts.AddRange((await store.ListDeliveriesAsync(scope, ct)).Select(static item => (item.Id, item.Fencing, NotificationText.Undelivered(item))));
                break;
            default:
                throw new InvalidOperationException($"There is no text for {kind}.");
        }

        return texts;
    }

    private async Task<Notification> SendAsync(Notification notification, CancellationToken ct)
    {
        var target = (await settings.ListCurrentAsync(ct)).FirstOrDefault(item => item.Id == notification.Workspace)?.Notifications.FirstOrDefault(item => item.Id == notification.Target);
        if (target is not { Enabled: true } || !target.Events.Contains(notification.Event))
        {
            return End(DeliveryStatus.Superseded, "The settings do not ask for this message any more.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(OutboxPolicy.Timeout);
        try
        {
            await channel.SendAsync(target, notification, timeout.Token);
            return End(DeliveryStatus.Sent, null);
        }
        catch (PublishException exception) when (exception.Failure is PublishFailure.Refused or PublishFailure.Missing or PublishFailure.Invalid)
        {
            return End(DeliveryStatus.Blocked, exception.Message);
        }
        catch (PublishException exception)
        {
            return Again(exception.Message, exception.RetryAfter);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Again("The receiver did not answer in time.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The type is enough: a text could repeat an address.
            return Again($"Unexpected error: {exception.GetType().Name}.");
        }

        Notification End(DeliveryStatus status, string? reason) => notification with { Status = status, Reason = reason, FinishedAt = time.GetUtcNow(), LeaseExpiresAt = null };

        // A message that waits for hours is worth less than a clear failure, so waiting uses up attempts too.
        Notification Again(string reason, TimeSpan? pause = null) => notification.Attempts >= OutboxPolicy.MaxAttempts ? End(DeliveryStatus.Failed, reason) : notification with
        {
            Status = DeliveryStatus.Pending,
            Reason = reason,
            LeaseExpiresAt = null,
            AvailableAt = time.GetUtcNow() + OutboxPolicy.Limit(pause ?? OutboxPolicy.Backoff(notification.Attempts)),
        };
    }
}

/// <param name="Id">Sent as <c>webhook-id</c>. A receiver can use it to recognize a repeated message.</param>
/// <param name="Target">Id in the settings.</param>
/// <param name="Event">What it tells.</param>
/// <param name="Status">Where it is.</param>
/// <param name="Attempts">How often it was sent.</param>
/// <param name="Reason">Why it is not there yet.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="FinishedAt">When it ended.</param>
public sealed record NotificationView(
    Guid Id, string Target, NotificationEvent Event, DeliveryStatus Status, int Attempts, string? Reason, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt)
{
    public static NotificationView From(Notification row) => new(row.Id, row.Target, row.Event, row.Status, row.Attempts, row.Reason, row.CreatedAt, row.FinishedAt);
}
