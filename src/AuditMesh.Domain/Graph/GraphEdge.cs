namespace Levante.AuditMesh.Domain.Graph;

/// <summary>How the link is known.</summary>
public enum EdgeOrigin
{
    /// <summary>The operator wrote it into the settings.</summary>
    Declared,

    /// <summary>Found in the source.</summary>
    Static,

    /// <summary>Both.</summary>
    DeclaredAndStatic,
}

public enum EdgeStrength
{
    /// <summary>One side is missing or several repositories fit.</summary>
    Unknown,

    /// <summary>Only a route fits. Another service can have the same one.</summary>
    Weak,

    /// <summary>A unique name, or a route together with a declared link.</summary>
    Strong,
}

/// <summary>The version the consumer uses, compared with the source of the provider in the same run.</summary>
public enum VersionState
{
    /// <summary>It cannot be told from the source.</summary>
    Unknown,

    /// <summary>The contract has no version, for example a route.</summary>
    NotVersioned,
    Same,

    /// <summary>The consumer uses an older package. The current source of the provider does not affect it before an upgrade.</summary>
    ConsumerOlder,
    ConsumerNewer,
}

/// <summary>A line of a file in the snapshot.</summary>
public sealed record GraphPlace(string Path, int Line);

/// <summary>A dependency, directed from the consumer to the provider, between two fixed commits.</summary>
public sealed record GraphEdge
{
    public required Guid RunId { get; init; }

    /// <summary>Unique within the run: <c>web>api/http/GET /api/orders/{}</c>.</summary>
    public required string Key { get; init; }

    /// <summary>Null: nobody in the run uses it. Others can exist.</summary>
    public RepositoryId? Consumer { get; init; }

    /// <summary>Null: nobody in the run offers it.</summary>
    public RepositoryId? Provider { get; init; }

    public required ContractType Type { get; init; }

    public required string Contract { get; init; }

    public required EdgeOrigin Origin { get; init; }

    public required EdgeStrength Strength { get; init; }

    public required VersionState Version { get; init; }

    public string? ConsumerVersion { get; init; }

    public string? ProviderVersion { get; init; }

    /// <summary>Null: the repository is not in the run.</summary>
    public CommitSha? ConsumerCommit { get; init; }

    public CommitSha? ProviderCommit { get; init; }

    public IReadOnlyList<GraphPlace> ConsumerPlaces { get; init; } = [];

    public IReadOnlyList<GraphPlace> ProviderPlaces { get; init; } = [];

    /// <summary>What is not known and what would settle it.</summary>
    public string? Note { get; init; }

    /// <summary>The current description of the provider against the earlier one and against the one of the consumer.</summary>
    public IReadOnlyList<ContractComparison> Comparisons { get; init; } = [];

    /// <summary>The worst result of the comparisons.</summary>
    public Compatibility Compatibility => Comparisons.Count == 0 ? Compatibility.NotCompared : Comparisons.Max(static item => item.Result);

    /// <summary>The consumer decides when a new version reaches it. An answer or an event of a running provider arrives at once.</summary>
    public bool IsPackage => Type is ContractType.Nuget or ContractType.MsbuildSdk or ContractType.Npm;

    /// <summary>Both sides are known, and the consumer uses the source of the provider that is in the run.</summary>
    public bool IsCurrent => Strength == EdgeStrength.Strong && Consumer is not null && Provider is not null
        && (!IsPackage || Version is VersionState.Same or VersionState.NotVersioned);

    /// <summary>A change of the provider reaches the consumer only after an upgrade.</summary>
    public bool WaitsForUpgrade => IsPackage && Version == VersionState.ConsumerOlder;
}
