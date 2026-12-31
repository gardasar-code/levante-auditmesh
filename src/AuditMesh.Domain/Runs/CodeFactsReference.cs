namespace Levante.AuditMesh.Domain.Runs;

/// <summary>Which facts of an analyzer a run used for one module. They depend on nothing but <see cref="InputHash"/>, so runs share them.</summary>
public sealed record CodeFactsReference
{
    public required Guid RunId { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required RepositoryId Repository { get; init; }

    /// <summary>Directory of the project. Empty: the files that belong to none.</summary>
    public required string Module { get; init; }

    public required string Language { get; init; }

    /// <summary>Hash of the version of the analyzer and of the content of every file it read.</summary>
    public required string InputHash { get; init; }

    /// <summary>The stored facts.</summary>
    public required string Sha256 { get; init; }
}
