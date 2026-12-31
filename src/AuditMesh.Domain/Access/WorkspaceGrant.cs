namespace Levante.AuditMesh.Domain.Access;

/// <summary>Access to one workspace, to all its repositories or only to the listed ones.</summary>
public sealed record WorkspaceGrant
{
    public required WorkspaceId Workspace { get; init; }

    /// <summary>Null means every repository. An empty set means none.</summary>
    public IReadOnlySet<RepositoryId>? Repositories { get; init; }

    public bool Covers(RepositoryId repository) => Repositories?.Contains(repository) ?? true;
}
