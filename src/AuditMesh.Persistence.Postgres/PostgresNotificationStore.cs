using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresNotificationStore(AuditMeshDbContext database, TimeProvider time) : INotificationStore
{
    /// <summary>For one event of one target. The next look takes the rest.</summary>
    private const int MaxNew = 50;

    public Task<int> CollectAsync(Func<CancellationToken, Task<int>> work, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync("notifications/collect", token);
            return await work(token);
        },
        ct);

    public async Task<IReadOnlyList<NotificationTarget>> KeepTargetsAsync(IReadOnlyCollection<(WorkspaceId Workspace, string Id)> targets, DateTimeOffset now, CancellationToken ct)
    {
        var known = await database.NotificationTargets.ToListAsync(ct);
        List<NotificationTarget> added = [.. targets.Except(known.Select(static row => (row.Workspace, row.Id))).Select(item => new NotificationTarget { Workspace = item.Workspace, Id = item.Id, Since = now })];
        List<NotificationTarget> gone = [.. known.Where(row => !targets.Contains((row.Workspace, row.Id)))];
        if (added.Count + gone.Count > 0)
        {
            database.AddRange(added);
            database.RemoveRange(gone);
            await database.SaveAsync(ct);
        }

        return [.. known.Except(gone), .. added];
    }

    public async Task<IReadOnlyList<AuditRun>> ListRunsAsync(NotificationScope scope, NotificationEvent kind, IReadOnlyCollection<RunStatus> statuses, CancellationToken ct)
    {
        var told = Told(scope, kind);
        var repositories = scope.Target.Repositories;
        return await database.Runs
            // A blocked audit has not finished. It is worth a message whenever it was started.
            .Where(row => row.Workspace == scope.Workspace && row.Repair == null && statuses.Contains(row.Status) && (row.FinishedAt == null || row.FinishedAt >= scope.Since))
            .If(repositories.Count > 0, row => row.Repositories.All(id => repositories.Contains(id)))
            .Where(row => !told.Any(item => item.SubjectId == row.Id && item.SubjectVersion == row.Version))
            .OrderBy(static row => row.Id).Take(MaxNew).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ApprovalRequest>> ListApprovalsAsync(NotificationScope scope, CancellationToken ct)
    {
        // A request does not say which repositories it concerns.
        if (scope.Target.Repositories.Count > 0)
        {
            return [];
        }

        var told = Told(scope, NotificationEvent.ApprovalWaiting);
        var now = time.GetUtcNow();
        return await database.Approvals.Where(row => row.Workspace == scope.Workspace && row.Status == ApprovalStatus.Waiting && row.ExpiresAt > now)
            .Where(row => !told.Any(item => item.SubjectId == row.Id)).OrderBy(static row => row.Id).Take(MaxNew).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Delivery>> ListDeliveriesAsync(NotificationScope scope, CancellationToken ct)
    {
        var told = Told(scope, NotificationEvent.DeliveryStuck);
        var repositories = scope.Target.Repositories;
        return await database.Deliveries
            .Where(row => row.Workspace == scope.Workspace && (row.Status == DeliveryStatus.Blocked || row.Status == DeliveryStatus.Failed) && row.FinishedAt >= scope.Since)
            .If(repositories.Count > 0, row => database.Findings.Any(finding => finding.Id == row.FindingId && finding.Repositories.All(id => repositories.Contains(id))))
            .Where(row => !told.Any(item => item.SubjectId == row.Id && item.SubjectVersion == row.Fencing))
            .OrderBy(static row => row.Id).Take(MaxNew).ToListAsync(ct);
    }

    public Task AddAsync(IReadOnlyList<Notification> notifications, CancellationToken ct)
    {
        database.AddRange(notifications);
        return database.SaveAsync(ct);
    }

    public Task<Notification?> ClaimAsync(TimeSpan lease, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync("notifications/claim", token);
            if (!await database.IsCurrentAsync(token))
            {
                return null;
            }

            var now = time.GetUtcNow();
            var found = await database.Notifications
                .Where(row => (row.Status == DeliveryStatus.Pending && row.AvailableAt <= now) || (row.Status == DeliveryStatus.Sending && row.LeaseExpiresAt <= now))
                .OrderBy(static row => row.AvailableAt).ThenBy(static row => row.Id).FirstOrDefaultAsync(token);
            if (found is null)
            {
                return null;
            }

            var claimed = found with { Status = DeliveryStatus.Sending, Attempts = found.Attempts + 1, Fencing = found.Fencing + 1, LeaseExpiresAt = now + lease };
            database.Update(claimed);
            await database.SaveAsync(token);
            return claimed;
        },
        ct);

    public async Task<bool> FinishAsync(Notification notification, CancellationToken ct) =>
        await database.Notifications.Where(row => row.Id == notification.Id && row.Status == DeliveryStatus.Sending && row.Fencing == notification.Fencing).ExecuteUpdateAsync(
            update => update.SetProperty(static row => row.Status, notification.Status).SetProperty(static row => row.Reason, notification.Reason)
                .SetProperty(static row => row.AvailableAt, notification.AvailableAt).SetProperty(static row => row.LeaseExpiresAt, notification.LeaseExpiresAt)
                .SetProperty(static row => row.FinishedAt, notification.FinishedAt),
            ct) == 1;

    public async Task<IReadOnlyList<Notification>> ListAsync(WorkspaceId workspace, PageRequest page, CancellationToken ct)
    {
        var after = page.AfterId;
        return await database.Notifications.Where(row => row.Workspace == workspace).If(after is not null, row => row.Id < after)
            .OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
    }

    private IQueryable<Notification> Told(NotificationScope scope, NotificationEvent kind) =>
        database.Notifications.Where(row => row.Workspace == scope.Workspace && row.Target == scope.Target.Id && row.Event == kind);
}
