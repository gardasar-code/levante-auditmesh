namespace Levante.AuditMesh.Domain.Publishing;

public enum PublicationStatus
{
    /// <summary>A dry run. Nothing left the installation.</summary>
    Planned,

    /// <summary>A person allowed exactly these texts for exactly this destination.</summary>
    Approved,

    /// <summary>A person decided that these texts are not sent.</summary>
    Refused,
}

/// <summary>What would be written into an issue tracker. The texts are frozen: an approval is valid for them only.</summary>
public sealed record Publication
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    /// <summary>Id in the settings.</summary>
    public required string Target { get; init; }

    /// <summary>Where the target pointed to when the plan was made.</summary>
    public required string Destination { get; init; }

    /// <summary>Repositories the texts speak about.</summary>
    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    /// <summary>JSON: the issues with their texts, and what was left out.</summary>
    public required string Content { get; init; }

    /// <summary>SHA-256 of the destination and the content.</summary>
    public required string ContentHash { get; init; }

    public required string CreatedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>After this moment it cannot be approved any more.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    public PublicationStatus Status { get; init; }

    public string? ApprovedBy { get; init; }

    public DateTimeOffset? ApprovedAt { get; init; }

    public string? RefusedBy { get; init; }

    public DateTimeOffset? RefusedAt { get; init; }

    /// <summary>Why, in the words of the person.</summary>
    public string? RefusalReason { get; init; }
}

public enum DeliveryStatus
{
    Pending,

    /// <summary>A worker has it.</summary>
    Sending,
    Sent,

    /// <summary>The finding or the target changed after the approval, so it was not sent.</summary>
    Superseded,

    /// <summary>Needs a person: a credential, a permission, the settings.</summary>
    Blocked,
    Failed,
}

/// <summary>One approved issue on its way out (the outbox).</summary>
public sealed record Delivery
{
    public required Guid Id { get; init; }

    public required Guid PublicationId { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required string Target { get; init; }

    public required string Destination { get; init; }

    public required Guid FindingId { get; init; }

    /// <summary>The version of the finding the text describes.</summary>
    public required long FindingVersion { get; init; }

    /// <summary>JSON: the text of the issue.</summary>
    public required string Content { get; init; }

    public DeliveryStatus Status { get; init; }

    public int Attempts { get; init; }

    /// <summary>Grows with every claim. A late worker has an old number.</summary>
    public long Fencing { get; init; }

    public required DateTimeOffset AvailableAt { get; init; }

    public DateTimeOffset? LeaseExpiresAt { get; init; }

    public string? Reason { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}

/// <summary>The issue of a finding in a tracker. There is one for a destination, whatever happens in between.</summary>
public sealed record ExternalIssue
{
    public required WorkspaceId Workspace { get; init; }

    public required string Destination { get; init; }

    public required Guid FindingId { get; init; }

    /// <summary>Number in the tracker.</summary>
    public required string ExternalId { get; init; }

    public required string Url { get; init; }

    /// <summary>What was written last.</summary>
    public required string ContentHash { get; init; }

    /// <summary>State in the tracker when it was seen last.</summary>
    public required bool Closed { get; init; }

    /// <summary>Somebody removed it from the tracker.</summary>
    public bool Missing { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset? CheckedAt { get; init; }
}
