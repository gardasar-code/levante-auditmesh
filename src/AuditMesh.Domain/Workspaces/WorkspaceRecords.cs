namespace Levante.AuditMesh.Domain.Workspaces;

public sealed record Workspace
{
    public required WorkspaceId Id { get; init; }

    /// <summary>Normalized settings without credentials.</summary>
    public required string Configuration { get; init; }

    public required string ConfigurationHash { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }
}

public sealed record Repository
{
    public required WorkspaceId Workspace { get; init; }

    public required RepositoryId Id { get; init; }

    /// <summary>False when the repository was removed from the settings. Its history stays.</summary>
    public bool Active { get; init; } = true;
}

public sealed record Schedule
{
    public required WorkspaceId Workspace { get; init; }

    public required string Id { get; init; }

    public required string Cron { get; init; }

    public required string TimeZone { get; init; }

    /// <summary>Set by an operator, not by the settings.</summary>
    public bool Paused { get; init; }

    public bool Active { get; init; } = true;

    public long Version { get; init; } = 1;
}
