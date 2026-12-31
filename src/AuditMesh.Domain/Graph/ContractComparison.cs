namespace Levante.AuditMesh.Domain.Graph;

/// <summary>What a change of a contract means for a consumer that knows only the version before. A later value is worse.</summary>
public enum Compatibility
{
    /// <summary>There were no two descriptions of the contract.</summary>
    NotCompared,
    Unchanged,
    Compatible,

    /// <summary>It depends on something that the descriptions do not say, or a part of them is not understood.</summary>
    Unknown,
    Breaking,
}

/// <summary>What the current description of the provider is compared with.</summary>
public enum ComparisonBasis
{
    /// <summary>The description at the commit the audit is compared with.</summary>
    EarlierCommit,

    /// <summary>The description the consumer holds.</summary>
    ConsumerCopy,
}

/// <summary>A description at a fixed commit. With these values the comparison can be repeated.</summary>
/// <param name="Repository">Where the file is.</param>
/// <param name="Commit">The commit.</param>
/// <param name="Path">The file.</param>
/// <param name="Line">Where the contract begins in it.</param>
/// <param name="ObjectId">Git id of the content.</param>
/// <param name="Version">Version the description names. Null when it names none.</param>
public sealed record SchemaPlace(RepositoryId Repository, CommitSha Commit, string Path, int Line, string ObjectId, string? Version);

/// <param name="Effect">What it means for the consumer.</param>
/// <param name="Element">Part of the contract, for example <c>response 200.customer.name</c>.</param>
/// <param name="Text">What is different.</param>
public sealed record ContractChange(Compatibility Effect, string Element, string Text);

/// <summary>Two descriptions of one contract, compared by a program. It shows what differs, not that a consumer relies on it.</summary>
public sealed record ContractComparison
{
    public const int MaxChanges = 50;

    public required ComparisonBasis Basis { get; init; }

    public required Compatibility Result { get; init; }

    public required SchemaPlace Before { get; init; }

    /// <summary>Null: the provider does not describe the contract any more. A break when it does not offer it either.</summary>
    public SchemaPlace? After { get; init; }

    /// <summary>The worst first, at most 50.</summary>
    public IReadOnlyList<ContractChange> Changes { get; init; } = [];

    /// <summary>Number of changes that are not listed.</summary>
    public int MoreChanges { get; init; }

    /// <summary>Parts that were not compared, with the reason.</summary>
    public IReadOnlyList<string> NotCompared { get; init; } = [];
}
