namespace Levante.AuditMesh.Domain.Agents;

/// <summary>What the last calls said about a provider. All runs share it, so one refusal is enough for everybody.</summary>
public sealed record ProviderState
{
    public required string Provider { get; init; }

    /// <summary>Why calls are held back. Null: they are not.</summary>
    public AgentFailureKind? Reason { get; init; }

    /// <summary>When the next call may try. Null together with a reason: an operator has to act.</summary>
    public DateTimeOffset? RetryAt { get; init; }

    /// <summary>Failures in a row.</summary>
    public int Failures { get; init; }

    public required DateTimeOffset ChangedAt { get; init; }
}
