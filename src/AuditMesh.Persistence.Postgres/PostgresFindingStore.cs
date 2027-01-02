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

    public async Task<IReadOnlyDictionary<Guid, OccurrenceDetails>> ListLastDetailsAsync(IReadOnlyCollection<Guid> findings, CancellationToken ct) =>
        (await ListLastAsync(findings, ct)).ToDictionary(static item => item.Key, static item => item.Value.Details);

    public async Task<IReadOnlyDictionary<Guid, LastLook>> ListLastLooksAsync(IReadOnlyCollection<Finding> findings, CancellationToken ct)
    {
        var ids = findings.Select(static item => item.Id).ToList();
        var resolved = findings.Where(static item => item.Status == FindingStatus.Resolved).Select(static item => item.Id).ToList();
        var seen = await ListLastAsync(ids, ct);
        // An open finding whose code is gone waits until the rest of the repository was checked, so this answer does not end anything.
        var answers = await database.Candidates
            .Where(row => row.FindingId != null && ids.Contains(row.FindingId.Value)
                && !database.Candidates.Unanswered().Any(open => open.Id == row.Id) && (row.Status != CandidateStatus.Gone || resolved.Contains(row.FindingId.Value)))
            .Join(database.Runs.WithResults(), static row => row.RunId, static run => run.Id, static (row, run) => new { FindingId = row.FindingId!.Value, RunId = run.Id, run.CreatedAt })
            .GroupBy(static item => item.FindingId).Select(static group => group.OrderByDescending(static item => item.CreatedAt).First()).ToDictionaryAsync(static item => item.FindingId, ct);
        var last = seen.ToDictionary(
            static item => item.Key, item => answers.TryGetValue(item.Key, out var answer) && answer.CreatedAt > item.Value.At ? answer.RunId : item.Value.RunId);
        var runs = last.Values.Distinct().ToList();
        var commits = (await database.Snapshots.Where(row => runs.Contains(row.RunId)).ToListAsync(ct)).ToLookup(static row => row.RunId);
        return seen.ToDictionary(
            static item => item.Key,
            item => new LastLook(item.Value.Details.Anchors, commits[last[item.Key]].ToDictionary(static row => row.Repository, static row => row.Commit)));
    }

    private async Task<IReadOnlyDictionary<Guid, (Guid RunId, DateTimeOffset At, OccurrenceDetails Details)>> ListLastAsync(IReadOnlyCollection<Guid> findings, CancellationToken ct) =>
        (await database.FindingOccurrences.Where(row => findings.Contains(row.FindingId))
            .Join(database.Runs, static row => row.RunId, static run => run.Id, static (row, run) => new { row.FindingId, row.RunId, run.CreatedAt, row.Details })
            .GroupBy(static item => item.FindingId).Select(static group => group.OrderByDescending(static item => item.CreatedAt).First()).ToListAsync(ct))
        .ToDictionary(static item => item.FindingId, static item => (item.RunId, item.CreatedAt, JsonSerializer.Deserialize<OccurrenceDetails>(item.Details, AuditMeshJson.Options)!));

    public async Task<IReadOnlyDictionary<RepositoryId, CommitSha>> GetConfirmedCommitsAsync(Guid findingId, CancellationToken ct)
    {
        var run = (await ListLastAsync([findingId], ct))[findingId].RunId;
        return await database.Snapshots.Where(row => row.RunId == run).ToDictionaryAsync(static row => row.Repository, static row => row.Commit, ct);
    }

    public async Task<(Candidate Check, DateTimeOffset At)?> FindLastCheckAsync(Guid findingId, CancellationToken ct)
    {
        var last = await database.Candidates.Where(row => row.FindingId == findingId)
            .Join(database.Runs.WithResults(), static row => row.RunId, static run => run.Id, static (row, run) => new { Check = row, run.CreatedAt, run.FinishedAt })
            .OrderByDescending(static item => item.CreatedAt).FirstOrDefaultAsync(ct);
        return last is null || (await ListLastAsync([findingId], ct))[findingId].At > last.CreatedAt ? null : (last.Check, last.FinishedAt ?? last.CreatedAt);
    }

    public async Task<IReadOnlyList<FindingEvent>> ListEventsAsync(Guid findingId, CancellationToken ct) =>
        await database.FindingEvents.Where(row => row.FindingId == findingId).OrderBy(static row => row.Version).ToListAsync(ct);

    public async Task<Guid> FindConfirmingRunAsync(Guid findingId, CancellationToken ct) => (await ListLastAsync([findingId], ct))[findingId].RunId;

    public async Task<IReadOnlyDictionary<Guid, (FindingEvent Event, FindingStatus? Before)>> ListDecisionsAsync(IReadOnlyCollection<Guid> findings, CancellationToken ct) =>
        await database.FindingEvents.Where(row => findings.Contains(row.FindingId) && row.RunId == null
                && database.Findings.Any(finding => finding.Id == row.FindingId && finding.Version == row.Version))
            .Select(row => new
            {
                Event = row,
                Before = database.FindingEvents.Where(other => other.FindingId == row.FindingId && other.Version < row.Version)
                    .OrderByDescending(static other => other.Version).Select(static other => (FindingStatus?)other.Status).FirstOrDefault(),
            })
            .ToDictionaryAsync(static item => item.Event.FindingId, static item => (item.Event, item.Before), ct);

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
