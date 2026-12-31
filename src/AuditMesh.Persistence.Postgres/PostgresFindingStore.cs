using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresFindingStore(AuditMeshDbContext database) : IFindingStore
{
    public Task LockAsync(WorkspaceId workspace, CancellationToken ct) => database.LockAsync($"findings/{workspace}", ct);

    public Task<Finding?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) =>
        database.Findings.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Id == id, ct);

    public Task<Finding?> FindByFingerprintAsync(WorkspaceId workspace, string fingerprint, CancellationToken ct) =>
        database.Findings.FirstOrDefaultAsync(
            row => row.Workspace == workspace && (row.Fingerprint == fingerprint
                || database.FindingAliases.Any(alias => alias.Workspace == workspace && alias.Fingerprint == fingerprint && alias.FindingId == row.Id)),
            ct);

    public async Task<IReadOnlyList<Finding>> ListAsync(WorkspaceId workspace, IReadOnlyCollection<FindingStatus> statuses, CancellationToken ct) =>
        await database.Findings.Where(row => row.Workspace == workspace && statuses.Contains(row.Status))
            .OrderBy(static row => row.LastVerifiedAt).ThenBy(static row => row.Id).ToListAsync(ct);

    public async Task<OccurrenceDetails> GetLastDetailsAsync(Guid findingId, CancellationToken ct) => JsonSerializer.Deserialize<OccurrenceDetails>(
        await database.FindingOccurrences.Where(row => row.FindingId == findingId)
            .Join(database.Runs, static row => row.RunId, static run => run.Id, static (row, run) => new { run.CreatedAt, row.Details })
            .OrderByDescending(static item => item.CreatedAt).Select(static item => item.Details).FirstAsync(ct),
        AuditMeshJson.Options)!;

    public async Task<IReadOnlyList<FindingEvent>> ListEventsAsync(Guid findingId, CancellationToken ct) =>
        await database.FindingEvents.Where(row => row.FindingId == findingId).OrderBy(static row => row.Version).ToListAsync(ct);

    public Task AddAsync(Finding finding, FindingEvent created, CancellationToken ct)
    {
        database.Add(finding);
        database.Add(created);
        return database.SaveAsync(ct);
    }

    public Task ChangeAsync(Finding finding, FindingEvent change, CancellationToken ct)
    {
        database.Add(change);
        return database.UpdateVersionedAsync(finding, finding.Version, ct);
    }

    public Task ObserveAsync(Finding finding, CancellationToken ct) => database.Findings.Where(row => row.Id == finding.Id).ExecuteUpdateAsync(
        set => set.SetProperty(static row => row.LastObservedAt, finding.LastObservedAt)
            .SetProperty(static row => row.LastVerifiedAt, finding.LastVerifiedAt)
            .SetProperty(static row => row.Severity, finding.Severity)
            .SetProperty(static row => row.Confidence, finding.Confidence),
        ct);

    public Task AddOccurrenceAsync(FindingOccurrence occurrence, CancellationToken ct)
    {
        database.Add(occurrence);
        return database.SaveAsync(ct);
    }

    public Task AddAliasAsync(FindingAlias added, CancellationToken ct)
    {
        database.Add(added);
        return database.SaveAsync(ct);
    }
}
