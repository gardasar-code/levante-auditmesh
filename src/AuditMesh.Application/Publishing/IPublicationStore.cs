using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Publishing;

namespace Levante.AuditMesh.Application.Publishing;

public interface IPublicationStore
{
    /// <summary>Approvals of one workspace go one after another until the end of the transaction.</summary>
    Task LockAsync(WorkspaceId workspace, CancellationToken ct);

    Task<Publication?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>The newest first. Only what speaks about visible repositories.</summary>
    Task<IReadOnlyList<Publication>> ListAsync(WorkspaceId workspace, IReadOnlySet<RepositoryId>? visible, Guid? finding, PageRequest page, CancellationToken ct);

    Task AddAsync(Publication publication, CancellationToken ct);

    Task UpdateAsync(Publication publication, CancellationToken ct);

    /// <summary>Saves the approval and the outbox together.</summary>
    Task ApproveAsync(Publication approved, IReadOnlyList<Delivery> deliveries, CancellationToken ct);

    Task<IReadOnlyList<Delivery>> ListDeliveriesAsync(Guid publicationId, CancellationToken ct);

    Task<Delivery?> FindDeliveryAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>Findings with a delivery to this destination that has not ended.</summary>
    Task<IReadOnlySet<Guid>> ListOpenDeliveriesAsync(string destination, CancellationToken ct);

    Task<IReadOnlyList<ExternalIssue>> ListIssuesAsync(WorkspaceId workspace, string destination, CancellationToken ct);

    Task<IReadOnlyList<ExternalIssue>> ListIssuesAsync(WorkspaceId workspace, Guid findingId, CancellationToken ct);

    /// <summary>Takes the next delivery. Not more than one at a time goes to one destination.</summary>
    Task<Delivery?> ClaimAsync(TimeSpan lease, CancellationToken ct);

    /// <summary>Saves the state together with the issue.</summary>
    /// <returns>False: another worker has the delivery. Nothing is written.</returns>
    Task<bool> FinishAsync(Delivery delivery, ExternalIssue? issue, CancellationToken ct);

    /// <summary>The issue of this place that was not looked at for the longest time.</summary>
    Task<ExternalIssue?> FindUncheckedAsync(WorkspaceId workspace, string destination, DateTimeOffset before, CancellationToken ct);

    /// <summary>Saves the state in the tracker, unless the issue was written in the meantime.</summary>
    Task SaveCheckAsync(ExternalIssue issue, CancellationToken ct);

    /// <summary>All issues of this place count as looked at.</summary>
    Task PostponeChecksAsync(WorkspaceId workspace, string destination, DateTimeOffset now, CancellationToken ct);

    /// <summary>Puts a stopped delivery back into the queue.</summary>
    Task RetryAsync(Delivery delivery, CancellationToken ct);
}
