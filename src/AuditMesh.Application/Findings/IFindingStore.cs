using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Findings;

/// <summary>What a run saw: the statement, its places in that snapshot and the check.</summary>
public sealed record OccurrenceDetails(CandidateStatement Statement, IReadOnlyList<EvidenceAnchor> Anchors, VerificationDetails Verification, string Artifact);

/// <summary>When a finding was last looked at with an answer, also when the answer was "undecided".</summary>
/// <param name="Anchors">Its places as they were last confirmed.</param>
/// <param name="Commits">What the run of the last look had read.</param>
public sealed record LastLook(IReadOnlyList<EvidenceAnchor> Anchors, IReadOnlyDictionary<RepositoryId, CommitSha> Commits);

public interface IFindingStore
{
    /// <summary>Two reconciliations of one workspace wait for each other until the end of the transaction.</summary>
    Task LockAsync(WorkspaceId workspace, CancellationToken ct);

    Task<Finding?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>By the fingerprint itself or by an alias.</summary>
    Task<Finding?> FindByFingerprintAsync(WorkspaceId workspace, string fingerprint, CancellationToken ct);

    Task<IReadOnlyList<Finding>> ListAsync(WorkspaceId workspace, IReadOnlyCollection<FindingStatus> statuses, CancellationToken ct);

    Task<OccurrenceDetails> GetLastDetailsAsync(Guid findingId, CancellationToken ct);

    /// <summary>For every one of these findings.</summary>
    Task<IReadOnlyDictionary<Guid, LastLook>> ListLastLooksAsync(IReadOnlyCollection<Finding> findings, CancellationToken ct);

    /// <summary>The same as <see cref="GetLastDetailsAsync"/> for many findings.</summary>
    Task<IReadOnlyDictionary<Guid, OccurrenceDetails>> ListLastDetailsAsync(IReadOnlyCollection<Guid> findings, CancellationToken ct);

    /// <summary>What the last run that confirmed the finding had read.</summary>
    Task<IReadOnlyDictionary<RepositoryId, CommitSha>> GetConfirmedCommitsAsync(Guid findingId, CancellationToken ct);

    /// <summary>The last time a finished run looked at the known finding, unless a later one confirmed it.</summary>
    Task<(Candidate Check, DateTimeOffset At)?> FindLastCheckAsync(Guid findingId, CancellationToken ct);

    /// <summary>The last audit that confirmed the finding.</summary>
    Task<Guid> FindConfirmingRunAsync(Guid findingId, CancellationToken ct);

    Task<IReadOnlyList<FindingEvent>> ListEventsAsync(Guid findingId, CancellationToken ct);

    /// <summary>The events of people that made the current state. A finding whose state comes from a check is not in the answer.</summary>
    Task<IReadOnlyDictionary<Guid, (FindingEvent Event, FindingStatus? Before)>> ListDecisionsAsync(IReadOnlyCollection<Guid> findings, CancellationToken ct);

    Task AddAsync(Finding finding, FindingEvent created, CancellationToken ct);

    /// <summary>Saves a copy with the next version and the event that explains it.</summary>
    Task ChangeAsync(Finding finding, FindingEvent change, CancellationToken ct);

    /// <summary>Saves dates and the assessment. The version stays, so a person who reads the finding gets no conflict.</summary>
    Task ObserveAsync(Finding finding, CancellationToken ct);

    Task AddOccurrenceAsync(FindingOccurrence occurrence, CancellationToken ct);

    Task AddAliasAsync(FindingAlias added, CancellationToken ct);
}
