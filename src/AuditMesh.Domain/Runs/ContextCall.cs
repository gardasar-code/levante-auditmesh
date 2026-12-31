namespace Levante.AuditMesh.Domain.Runs;

public enum ContextStatus
{
    Received,

    /// <summary>The server did not answer or reported an error.</summary>
    Unavailable,

    /// <summary>The answer or the server is not what was approved.</summary>
    Denied,

    /// <summary>Did not fit into the limit of calls.</summary>
    Skipped,
}

/// <summary>One question of a run to an external source of context. The answer explains, it proves nothing.</summary>
public sealed record ContextCall
{
    public required Guid Id { get; init; }

    public required Guid RunId { get; init; }

    /// <summary>Id in the settings.</summary>
    public required string Server { get; init; }

    /// <summary>Name of a tool or the template of a resource.</summary>
    public required string Capability { get; init; }

    /// <summary>The approved digest of the capability: its version.</summary>
    public required string Digest { get; init; }

    /// <summary>JSON object. Names from the graph, never source code.</summary>
    public required string Arguments { get; init; }

    /// <summary>Keys of the units that use the answer.</summary>
    public required IReadOnlyList<string> Units { get; init; }

    public required ContextStatus Status { get; init; }

    public string? Reason { get; init; }

    /// <summary>Version of the server, as it says itself.</summary>
    public string? ServerVersion { get; init; }

    public required DateTimeOffset RequestedAt { get; init; }

    public required int DurationMs { get; init; }

    /// <summary>The stored answer.</summary>
    public string? Sha256 { get; init; }

    public int? Size { get; init; }
}
