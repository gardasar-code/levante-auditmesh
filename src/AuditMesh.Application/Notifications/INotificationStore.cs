using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Notifications;

/// <param name="Workspace">The workspace.</param>
/// <param name="Target">The target.</param>
/// <param name="Since">Older changes are not told.</param>
public sealed record NotificationScope(WorkspaceId Workspace, NotificationSettings Target, DateTimeOffset Since);

public interface INotificationStore
{
    /// <summary>One collector at a time.</summary>
    Task<int> CollectAsync(Func<CancellationToken, Task<int>> work, CancellationToken ct);

    /// <summary>Remembers new targets and forgets those that are not in the list: they start again from the present when they return.</summary>
    Task<IReadOnlyList<NotificationTarget>> KeepTargetsAsync(IReadOnlyCollection<(WorkspaceId Workspace, string Id)> targets, DateTimeOffset now, CancellationToken ct);

    /// <summary>Audits in one of the states without a message of this kind.</summary>
    Task<IReadOnlyList<AuditRun>> ListRunsAsync(NotificationScope scope, NotificationEvent kind, IReadOnlyCollection<RunStatus> statuses, CancellationToken ct);

    Task<IReadOnlyList<ApprovalRequest>> ListApprovalsAsync(NotificationScope scope, CancellationToken ct);

    Task<IReadOnlyList<Delivery>> ListDeliveriesAsync(NotificationScope scope, CancellationToken ct);

    Task AddAsync(IReadOnlyList<Notification> notifications, CancellationToken ct);

    Task<Notification?> ClaimAsync(TimeSpan lease, CancellationToken ct);

    /// <returns>False: another worker has the message. Nothing is written.</returns>
    Task<bool> FinishAsync(Notification notification, CancellationToken ct);

    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<Notification>> ListAsync(WorkspaceId workspace, PageRequest page, CancellationToken ct);
}

/// <summary>Sends one message. An operation runs once; repeating is decided outside.</summary>
public interface INotificationChannel
{
    /// <exception cref="Publishing.PublishException">The receiver did not take it.</exception>
    Task SendAsync(NotificationSettings target, Notification notification, CancellationToken ct);
}
