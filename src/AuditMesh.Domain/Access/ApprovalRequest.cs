namespace Levante.AuditMesh.Domain.Access;

public enum ApprovalStatus
{
    /// <summary>A person has not decided yet.</summary>
    Waiting,
    Approved,
    Refused,

    /// <summary>The command was executed. The approval covers nothing more.</summary>
    Used,

    /// <summary>Nobody decided, or nobody used the decision in time. It follows from the time and is never stored.</summary>
    Expired,
}

/// <summary>A command of a client that waits for a person (ADR-028). It covers one request: another key or another content needs another approval.</summary>
public sealed record ApprovalRequest
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required string Requester { get; init; }

    public required string Command { get; init; }

    public required string IdempotencyKey { get; init; }

    /// <summary>SHA-256 of the command. What is executed is exactly what was approved.</summary>
    public required string ContentHash { get; init; }

    public required string Subject { get; init; }

    /// <summary>JSON for the person who decides, without secrets.</summary>
    public required string Content { get; init; }

    /// <summary>Who decides needs it, like the client itself.</summary>
    public required AccessRight Right { get; init; }

    public required ApprovalStatus Status { get; init; }

    public required DateTimeOffset RequestedAt { get; init; }

    /// <summary>End of the waiting, after an approval the end of the approval.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    public string? DecidedBy { get; init; }

    public DateTimeOffset? DecidedAt { get; init; }

    /// <summary>Why it was refused, in the words of the person.</summary>
    public string? Reason { get; init; }

    /// <summary>What the executed command made, for example the audit.</summary>
    public Guid? Reference { get; init; }

    public ApprovalStatus StatusAt(DateTimeOffset now) =>
        Status is ApprovalStatus.Waiting or ApprovalStatus.Approved && ExpiresAt <= now ? ApprovalStatus.Expired : Status;
}
