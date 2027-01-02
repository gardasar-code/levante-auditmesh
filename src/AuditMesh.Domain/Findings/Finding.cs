namespace Levante.AuditMesh.Domain.Findings;

public enum Severity
{
    Info,
    Low,
    Medium,
    High,
    Critical,
}

/// <summary>How strong the evidence is. It is not a probability.</summary>
public enum Confidence
{
    Low,
    Medium,
    High,
}

public enum FindingStatus
{
    Open,

    /// <summary>The current source was checked and the defect is absent.</summary>
    Resolved,

    /// <summary>The same defect came back.</summary>
    Regressed,
    AcceptedRisk,
    FalsePositive,
    Suppressed,
}

/// <summary>What a check knew when it resolved a finding. Only the first one speaks of a repair.</summary>
public enum Resolution
{
    /// <summary>The files of the finding or of what contradicts it changed since it was confirmed.</summary>
    CodeChanged,

    /// <summary>None of these files changed: a later check refuted what an earlier one confirmed. Nobody repaired it.</summary>
    SameCode,

    /// <summary>The quoted code does not exist any more.</summary>
    CodeGone,
}

/// <summary>The current state of a defect. The history is in <see cref="FindingEvent"/>.</summary>
public sealed record Finding
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    /// <summary>Unique within the workspace (ADR-011).</summary>
    public required string Fingerprint { get; init; }

    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    public required string Rule { get; init; }

    public required string Title { get; init; }

    public required Severity Severity { get; init; }

    public required Confidence Confidence { get; init; }

    public FindingStatus Status { get; init; } = FindingStatus.Open;

    /// <summary>Only of a resolved one. Null: nobody could compare the code.</summary>
    public Resolution? Resolution { get; init; }

    public required DateTimeOffset FirstObservedAt { get; init; }

    public required DateTimeOffset LastObservedAt { get; init; }

    /// <summary>When the current source was last checked for it, with any result.</summary>
    public required DateTimeOffset LastVerifiedAt { get; init; }

    /// <summary>When an accepted risk or a suppression ends.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    public long Version { get; init; } = 1;
}

/// <summary>Another fingerprint of the same finding, for example before a rename.</summary>
public sealed record FindingAlias
{
    public required WorkspaceId Workspace { get; init; }

    public required string Fingerprint { get; init; }

    public required Guid FindingId { get; init; }
}

/// <summary>A run saw the finding.</summary>
public sealed record FindingOccurrence
{
    public required Guid FindingId { get; init; }

    public required Guid RunId { get; init; }

    /// <summary>The checked candidate with its evidence.</summary>
    public required string Details { get; init; }
}

/// <summary>A change of a finding. Events are only added.</summary>
public sealed record FindingEvent
{
    public required Guid FindingId { get; init; }

    /// <summary>The version of the finding this event created.</summary>
    public required long Version { get; init; }

    public required DateTimeOffset At { get; init; }

    public required string Actor { get; init; }

    public required FindingStatus Status { get; init; }

    public Resolution? Resolution { get; init; }

    public string? Reason { get; init; }

    public Guid? RunId { get; init; }

    /// <summary>When an accepted risk or a suppression ends.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }
}

public enum Sensitivity
{
    /// <summary>Metadata only.</summary>
    Normal,

    /// <summary>Contains source code.</summary>
    Source,

    /// <summary>What an agent was asked and what it answered. Only for administrators (ADR-039).</summary>
    Exchange,
}

/// <summary>A file in the artifact storage, addressed by its content.</summary>
public sealed record EvidenceArtifact
{
    public required WorkspaceId Workspace { get; init; }

    public required string Sha256 { get; init; }

    /// <summary>Repositories it speaks about. A reader has to be allowed to see all of them.</summary>
    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    public required string MediaType { get; init; }

    public required long Size { get; init; }

    public required Sensitivity Sensitivity { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When the file was removed because its time was over.</summary>
    public DateTimeOffset? RemovedAt { get; init; }
}
