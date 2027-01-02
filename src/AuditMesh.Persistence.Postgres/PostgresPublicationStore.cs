using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Publishing;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresPublicationStore(AuditMeshDbContext database, TimeProvider time) : IPublicationStore
{
    public Task LockAsync(WorkspaceId workspace, CancellationToken ct) => database.LockAsync($"publications/{workspace}", ct);

    public Task<Publication?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) =>
        database.Publications.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public async Task<IReadOnlyList<Publication>> ListAsync(WorkspaceId workspace, IReadOnlySet<RepositoryId>? visible, Guid? finding, PageRequest page, CancellationToken ct)
    {
        var after = page.AfterId;
        return await database.Publications.Where(row => row.Workspace == workspace)
            .If(visible is not null, row => row.Repositories.All(id => visible!.Contains(id)))
            .If(after is not null, row => row.Id < after)
            .If(finding is not null, row => EF.Functions.JsonContains(row.Content, $$"""{"issues":[{"findingId":"{{finding}}"}]}"""))
            .OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
    }

    public Task AddAsync(Publication publication, CancellationToken ct)
    {
        database.Add(publication);
        return database.SaveAsync(ct);
    }

    public Task UpdateAsync(Publication publication, CancellationToken ct)
    {
        database.Update(publication);
        return database.SaveAsync(ct);
    }

    public Task ApproveAsync(Publication approved, IReadOnlyList<Delivery> deliveries, CancellationToken ct)
    {
        database.Update(approved);
        database.AddRange(deliveries);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<Delivery>> ListDeliveriesAsync(Guid publicationId, CancellationToken ct) =>
        await database.Deliveries.Where(row => row.PublicationId == publicationId).OrderBy(static row => row.Id).ToListAsync(ct);

    public Task<Delivery?> FindDeliveryAsync(WorkspaceId workspace, Guid id, CancellationToken ct) =>
        database.Deliveries.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public async Task<IReadOnlySet<Guid>> ListOpenDeliveriesAsync(string destination, CancellationToken ct) =>
        await database.Deliveries.Where(row => row.Destination == destination && (row.Status == DeliveryStatus.Pending || row.Status == DeliveryStatus.Sending))
            .Select(static row => row.FindingId).ToHashSetAsync(ct);

    public async Task<IReadOnlyList<ExternalIssue>> ListIssuesAsync(WorkspaceId workspace, string destination, CancellationToken ct) =>
        await database.ExternalIssues.Where(row => row.Workspace == workspace && row.Destination == destination).ToListAsync(ct);

    public async Task<IReadOnlyList<ExternalIssue>> ListIssuesAsync(WorkspaceId workspace, Guid findingId, CancellationToken ct) =>
        await database.ExternalIssues.Where(row => row.Workspace == workspace && row.FindingId == findingId).OrderBy(static row => row.Destination).ToListAsync(ct);

    public Task<Delivery?> ClaimAsync(TimeSpan lease, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync("publications/claim", token);
            if (!await database.IsCurrentAsync(token))
            {
                return null;
            }

            var now = time.GetUtcNow();
            var found = await database.Deliveries
                .Where(row => (row.Status == DeliveryStatus.Pending && row.AvailableAt <= now) || (row.Status == DeliveryStatus.Sending && row.LeaseExpiresAt <= now))
                .Where(row => !database.Deliveries.Any(other => other.Destination == row.Destination && other.Status == DeliveryStatus.Sending && other.LeaseExpiresAt > now))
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

    public Task<bool> FinishAsync(Delivery delivery, ExternalIssue? issue, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            var held = await database.Deliveries.FromSql($"SELECT * FROM auditmesh.deliveries WHERE id = {delivery.Id} FOR UPDATE").SingleAsync(token);
            if (held.Status != DeliveryStatus.Sending || held.Fencing != delivery.Fencing)
            {
                return false;
            }

            database.Update(delivery);
            if (issue is not null)
            {
                var known = await database.ExternalIssues.AnyAsync(
                    row => row.Workspace == issue.Workspace && row.Destination == issue.Destination && row.FindingId == issue.FindingId, token);
                database.Entry(issue).State = known ? EntityState.Modified : EntityState.Added;
            }

            await database.SaveAsync(token);
            return true;
        },
        ct);

    public Task<ExternalIssue?> FindUncheckedAsync(WorkspaceId workspace, string destination, DateTimeOffset before, CancellationToken ct) => database.ExternalIssues
        .Where(row => row.Workspace == workspace && row.Destination == destination && (row.CheckedAt == null || row.CheckedAt < before))
        .OrderBy(static row => row.CheckedAt).ThenBy(static row => row.FindingId).FirstOrDefaultAsync(ct);

    public Task SaveCheckAsync(ExternalIssue issue, CancellationToken ct) => database.ExternalIssues
        .Where(row => row.Workspace == issue.Workspace && row.Destination == issue.Destination && row.FindingId == issue.FindingId && row.UpdatedAt == issue.UpdatedAt)
        .ExecuteUpdateAsync(
            set => set.SetProperty(static row => row.Closed, issue.Closed).SetProperty(static row => row.Missing, issue.Missing).SetProperty(static row => row.CheckedAt, issue.CheckedAt), ct);

    public Task PostponeChecksAsync(WorkspaceId workspace, string destination, DateTimeOffset now, CancellationToken ct) => database.ExternalIssues
        .Where(row => row.Workspace == workspace && row.Destination == destination).ExecuteUpdateAsync(set => set.SetProperty(static row => row.CheckedAt, now), ct);

    public Task RetryAsync(Delivery delivery, CancellationToken ct)
    {
        database.Update(delivery);
        return database.SaveAsync(ct);
    }
}
