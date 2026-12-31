namespace Levante.AuditMesh.Domain.Findings;

public enum CandidateStatus
{
    /// <summary>Waits for an independent check.</summary>
    Pending,

    /// <summary>Its evidence does not exist in the snapshot.</summary>
    Rejected,
    Confirmed,

    /// <summary>Concrete evidence contradicts it.</summary>
    Refuted,

    /// <summary>Neither proved nor contradicted.</summary>
    Inconclusive,
}

/// <summary>A place in a snapshot. The hash makes it possible to check it later.</summary>
public sealed record EvidenceAnchor
{
    public required RepositoryId Repository { get; init; }

    public required CommitSha Commit { get; init; }

    public required string Path { get; init; }

    public string? Symbol { get; init; }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }

    /// <summary>SHA-256 of the lines joined with a line feed, without the last one.</summary>
    public required string Sha256 { get; init; }
}

/// <summary>A statement of an agent. It becomes a finding only after a check.</summary>
public sealed record Candidate
{
    public required Guid Id { get; init; }

    public required Guid RunId { get; init; }

    public required string UnitKey { get; init; }

    public required string Rule { get; init; }

    /// <summary>JSON: the checked statement with its evidence.</summary>
    public required string Details { get; init; }

    public CandidateStatus Status { get; init; } = CandidateStatus.Pending;

    public string? Reason { get; init; }

    /// <summary>JSON: the answer of the check.</summary>
    public string? Verification { get; init; }

    /// <summary>SHA-256 of the evidence file.</summary>
    public string? Artifact { get; init; }
}
