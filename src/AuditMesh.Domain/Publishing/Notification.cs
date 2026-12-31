namespace Levante.AuditMesh.Domain.Publishing;

public enum NotificationEvent
{
    AuditFinished,

    /// <summary>An audit failed or needs an operator.</summary>
    AuditStuck,

    /// <summary>A client asks a person to allow a command.</summary>
    ApprovalWaiting,

    /// <summary>An approved issue could not be written.</summary>
    DeliveryStuck,
}

/// <summary>One short message on its way out. There is one for a target, an event and a subject.</summary>
public sealed record Notification
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    /// <summary>Id in the settings.</summary>
    public required string Target { get; init; }

    public required NotificationEvent Event { get; init; }

    /// <summary>Id of the audit, the approval or the delivery.</summary>
    public required Guid SubjectId { get; init; }

    /// <summary>Its state: an audit that is blocked again after an operator continued it is worth another message.</summary>
    public required long SubjectVersion { get; init; }

    /// <summary>The body exactly as it is sent. Text and not JSON for the database: a signature belongs to these bytes.</summary>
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

/// <summary>Since when a target of the settings gets messages. What happened before is not told.</summary>
public sealed record NotificationTarget
{
    public required WorkspaceId Workspace { get; init; }

    public required string Id { get; init; }

    public required DateTimeOffset Since { get; init; }
}
