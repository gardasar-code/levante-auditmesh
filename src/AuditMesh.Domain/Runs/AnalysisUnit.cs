namespace Levante.AuditMesh.Domain.Runs;

public enum UnitStatus
{
    /// <summary>Waits for its task.</summary>
    Planned,

    /// <summary>The analysis ended with a valid answer, also when it found nothing.</summary>
    Checked,

    /// <summary>The same files were checked by an earlier run with the same version of the profile.</summary>
    Reused,

    /// <summary>Did not fit into the limits of the run. A later run takes it first.</summary>
    Deferred,

    /// <summary>No valid answer.</summary>
    Failed,
}

/// <summary>Files that are analyzed together from one point of view.</summary>
public sealed record AnalysisUnit
{
    public required Guid RunId { get; init; }

    /// <summary>Unique within the run, readable: <c>api/src/Orders.Api#1/security</c>.</summary>
    public required string Key { get; init; }

    public required RepositoryId Repository { get; init; }

    public required string Profile { get; init; }

    public required int ProfileVersion { get; init; }

    /// <summary>Paths in the snapshot of the run.</summary>
    public required IReadOnlyList<string> Files { get; init; }

    /// <summary>The provider, when the unit is a link between two repositories. <see cref="Repository"/> is the consumer then.</summary>
    public RepositoryId? RelatedRepository { get; init; }

    public IReadOnlyList<string> RelatedFiles { get; init; } = [];

    public required long Bytes { get; init; }

    /// <summary>Hash of the files and of the version of the profile. The same hash means the same question.</summary>
    public required string ContentHash { get; init; }

    /// <summary>Only for the order of work. It says nothing about defects.</summary>
    public required int Risk { get; init; }

    public UnitStatus Status { get; init; } = UnitStatus.Planned;

    public string? Reason { get; init; }

    public IReadOnlyList<string> FilesOf(RepositoryId repository) =>
        repository == Repository ? Files : repository == RelatedRepository ? RelatedFiles : [];

    public bool Covers(RepositoryId repository) => Repository == repository || RelatedRepository == repository;
}

public enum GapKind
{
    /// <summary>Not a subject of the audit: a setting or the kind of the file.</summary>
    Excluded,

    /// <summary>Would be a subject, but this version cannot read it.</summary>
    Unsupported,

    /// <summary>Did not fit into the limits.</summary>
    Deferred,

    /// <summary>An agent looks at the files, but without the help of a compiler.</summary>
    WithoutFacts,

    /// <summary>Hold known findings that were due for another look and did not fit into the limits.</summary>
    NotRechecked,
}

/// <summary>What is missing about files of a snapshot. For <see cref="GapKind.WithoutFacts"/> and <see cref="GapKind.NotRechecked"/> a unit can still look at them.</summary>
public sealed record CoverageGap
{
    public const int MaxExamples = 50;

    public required Guid RunId { get; init; }

    public required RepositoryId Repository { get; init; }

    public required GapKind Kind { get; init; }

    public required string Reason { get; init; }

    public required int Files { get; init; }

    /// <summary>The first <see cref="MaxExamples"/> paths.</summary>
    public required IReadOnlyList<string> Examples { get; init; }
}
