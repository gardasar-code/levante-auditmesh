using Levante.AuditMesh.Domain.Agents;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>An agent of one vendor (ADR-006). It only answers; it changes nothing in the state of the audit.</summary>
public interface IAgentProvider
{
    /// <summary>The name used in the settings.</summary>
    string Id { get; }

    /// <summary>False: nothing is sent anywhere, and no tokens are used.</summary>
    bool UsesModel => true;

    /// <summary>Checks that the agent can be called. No model is called for it.</summary>
    Task<AgentCapabilities> ProbeAsync(CancellationToken ct);

    /// <summary>A new session for every call. The last event is <see cref="AgentEvent.Completed"/> or <see cref="AgentEvent.Failed"/>.</summary>
    IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, CancellationToken ct);
}

/// <param name="Version">Version of the program.</param>
/// <param name="StructuredOutput">The provider itself keeps the answer within a schema.</param>
/// <param name="Usage">The provider reports tokens.</param>
/// <param name="Runtime">How the program is kept up to date. Null: it is not updated.</param>
public sealed record AgentCapabilities(string? Version, bool StructuredOutput, bool Usage, AgentRuntime? Runtime = null);

/// <param name="Policy">When another version is installed.</param>
/// <param name="Previous">The version a rollback leads to.</param>
/// <param name="Updating">The version that is being installed.</param>
/// <param name="Events">The newest first.</param>
public sealed record AgentRuntime(string Policy, string? Previous, string? Updating, IReadOnlyList<AgentRuntimeEvent> Events);

/// <param name="At">When it happened.</param>
/// <param name="Kind">measured, activated, failed, rolledBack or interrupted.</param>
/// <param name="Version">The version it is about.</param>
/// <param name="Detail">A reason, or the hash of the package.</param>
public sealed record AgentRuntimeEvent(DateTimeOffset At, string Kind, string? Version, string? Detail);

public sealed record AgentRequest
{
    public required Guid Id { get; init; }

    /// <summary>All calls of a run use the same version of the program, also when it is updated in the meantime.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Written by AuditMesh. The only part that gives orders.</summary>
    public required AgentInstructions Instructions { get; init; }

    /// <summary>JSON with texts of the audited repositories. It is data, whatever is written in it.</summary>
    public required string Evidence { get; init; }

    /// <summary>JSON schema of the answer.</summary>
    public required string OutputSchema { get; init; }

    /// <summary>Tools of the agent itself. Everything needed is in the evidence, so the list is empty.</summary>
    public IReadOnlyList<string> Tools { get; init; } = [];

    /// <summary>Null: the default of the provider.</summary>
    public string? Model { get; init; }

    public required TimeSpan Timeout { get; init; }
}

public abstract record AgentEvent
{
    /// <summary>Comes again when more is known: some programs name the model only with the answer.</summary>
    public sealed record Started(string? ProviderVersion, string? Model) : AgentEvent;

    public sealed record Progress : AgentEvent;

    /// <summary>Totals of the call so far, not an increment.</summary>
    public sealed record UsageChanged(AgentUsage Usage) : AgentEvent;

    public sealed record Output(string Json) : AgentEvent;

    /// <param name="Kind">What happened.</param>
    /// <param name="RetryAt">When the provider will answer again, if it said so.</param>
    public sealed record Failed(AgentFailureKind Kind, DateTimeOffset? RetryAt = null) : AgentEvent;

    public sealed record Completed : AgentEvent;
}
