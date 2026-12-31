using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Findings;

/// <summary>What a run saw: the statement, its places in that snapshot and the check.</summary>
public sealed record OccurrenceDetails(CandidateStatement Statement, IReadOnlyList<EvidenceAnchor> Anchors, VerificationDetails Verification, string Artifact);

public interface IFindingStore
{
    /// <summary>Two reconciliations of one workspace wait for each other until the end of the transaction.</summary>
    Task LockAsync(WorkspaceId workspace, CancellationToken ct);

    Task<Finding?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct);

    /// <summary>By the fingerprint itself or by an alias.</summary>
    Task<Finding?> FindByFingerprintAsync(WorkspaceId workspace, string fingerprint, CancellationToken ct);

    Task<IReadOnlyList<Finding>> ListAsync(WorkspaceId workspace, IReadOnlyCollection<FindingStatus> statuses, CancellationToken ct);

    Task<OccurrenceDetails> GetLastDetailsAsync(Guid findingId, CancellationToken ct);

    Task<IReadOnlyList<FindingEvent>> ListEventsAsync(Guid findingId, CancellationToken ct);

    Task AddAsync(Finding finding, FindingEvent created, CancellationToken ct);

    /// <summary>Saves a copy with the next version and the event that explains it.</summary>
    Task ChangeAsync(Finding finding, FindingEvent change, CancellationToken ct);

    /// <summary>Saves dates and the assessment. The version stays, so a person who reads the finding gets no conflict.</summary>
    Task ObserveAsync(Finding finding, CancellationToken ct);

    Task AddOccurrenceAsync(FindingOccurrence occurrence, CancellationToken ct);

    Task AddAliasAsync(FindingAlias added, CancellationToken ct);
}
