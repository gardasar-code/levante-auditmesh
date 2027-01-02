using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Domain.Agents;

public enum AgentFailureKind
{
    /// <summary>The program is missing or does not answer.</summary>
    Unavailable,

    /// <summary>The executor cannot run the agent in isolation. Nothing else may run it.</summary>
    NotIsolated,

    /// <summary>All places of the executor are taken. The agent was not started.</summary>
    Busy,

    /// <summary>The executor or its engine is starting or has stopped. The agent was not started.</summary>
    NoExecutor,

    /// <summary>The account is not accepted.</summary>
    Authentication,

    /// <summary>The account has no more calls until some moment.</summary>
    Quota,

    /// <summary>Too many calls at once.</summary>
    RateLimit,

    /// <summary>The model declined.</summary>
    Refusal,
    Timeout,

    /// <summary>The answer does not follow the schema or is too large.</summary>
    Malformed,
    Cancelled,

    /// <summary>The provider does not know the model or a part of the request. Another try gives the same.</summary>
    Unsupported,

    /// <summary>The question is longer than the model reads.</summary>
    TooLong,
}

/// <summary>Tokens as the provider reported them. Null means that it did not. The input includes its cached part.</summary>
public sealed record AgentUsage(long? InputTokens = null, long? CachedInputTokens = null, long? OutputTokens = null);

/// <summary>One call of an agent, also a failed one: exactly what was asked, and who answered.</summary>
public sealed record AgentExecution
{
    public required Guid Id { get; init; }

    public required Guid RunId { get; init; }

    public required RunStage Stage { get; init; }

    /// <summary>Key of the task in the queue.</summary>
    public required string TaskKey { get; init; }

    public required string Provider { get; init; }

    /// <summary>Reported by the provider, otherwise unknown.</summary>
    public string? ProviderVersion { get; init; }

    /// <summary>From the settings. Null: the provider chose.</summary>
    public string? RequestedModel { get; init; }

    /// <summary>The model that answered, when the provider names it.</summary>
    public string? Model { get; init; }

    public required string Prompt { get; init; }

    public required int PromptVersion { get; init; }

    /// <summary>Hash of the complete instructions.</summary>
    public required string InstructionsHash { get; init; }

    /// <summary>Hash of the documents that were sent.</summary>
    public required string EvidenceHash { get; init; }

    public int? ProfileVersion { get; init; }

    public required int SchemaVersion { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Null while it runs and when the worker disappeared.</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    public AgentFailureKind? Failure { get; init; }

    public long? InputTokens { get; init; }

    public long? CachedInputTokens { get; init; }

    public long? OutputTokens { get; init; }

    /// <summary>What the limits count: the reported tokens, otherwise an upper estimate. It is not a statement about the usage.</summary>
    public long CountedTokens { get; init; }

    /// <summary>Address of the file with the question and the answer. Null: it was not kept.</summary>
    public string? Exchange { get; init; }
}
