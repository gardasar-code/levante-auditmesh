using Levante.AuditMesh.Domain.Runs;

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

    public required ScheduleOrigin Origin { get; init; }

    public required RunMode Mode { get; init; }

    public string? Group { get; init; }

    /// <summary>Without them and without a group the whole workspace is audited.</summary>
    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    /// <summary>Set by an operator, not by the settings.</summary>
    public bool Paused { get; init; }

    /// <summary>False when the settings switched it off or do not have it, or its repositories, any more.</summary>
    public bool Active { get; init; } = true;

    /// <summary>The newest planned moment that got no audit of its own. Null: none since the schedule was written.</summary>
    public DateTimeOffset? MissedAt { get; init; }

    /// <summary>How many moments passed together with that one.</summary>
    public int MissedCount { get; init; }

    public MissedReason? MissedReason { get; init; }

    public long Version { get; init; } = 1;
}

public enum MissedReason
{
    /// <summary>Nobody was there to start an audit. One audit makes up for all of them.</summary>
    NotRunning,

    /// <summary>Too many audits were waiting already. Nothing makes up for it.</summary>
    QueueFull,
}

/// <summary>Who owns a schedule. Only the owner changes it; both can be paused.</summary>
public enum ScheduleOrigin
{
    /// <summary>The settings file.</summary>
    Settings,

    /// <summary>An operator, through the API or the portal.</summary>
    Operator,
}

/// <summary>What an administrator decided about an external server. It can only take away what the settings approve.</summary>
public sealed record ConnectionState
{
    public required WorkspaceId Workspace { get; init; }

    /// <summary>Id in the settings.</summary>
    public required string Server { get; init; }

    public required bool Suspended { get; init; }

    public long Version { get; init; } = 1;
}
