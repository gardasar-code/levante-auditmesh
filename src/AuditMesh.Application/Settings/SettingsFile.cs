using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Settings;

/// <summary>The settings file as an operator writes it. A key that is not here is an error.</summary>
public sealed record SettingsFile
{
    public const int SupportedVersion = 1;

    public required int SchemaVersion { get; init; }

    public DefaultsSection Defaults { get; init; } = new();

    public required IReadOnlyList<WorkspaceSection> Workspaces { get; init; }
}

/// <summary>Values for everything below that does not set its own.</summary>
public sealed record DefaultsSection
{
    public string? Provider { get; init; }

    public string? Branch { get; init; }

    public string? TimeZone { get; init; }

    public IReadOnlyList<string>? Profiles { get; init; }

    public IReadOnlyList<string>? Exclude { get; init; }
}

public sealed record WorkspaceSection
{
    public required WorkspaceId Id { get; init; }

    public string? Provider { get; init; }

    public string? Model { get; init; }

    public AgentSettings Agents { get; init; } = new();

    public DefaultsSection Defaults { get; init; } = new();

    public LimitSettings Limits { get; init; } = new();

    public required IReadOnlyList<RepositorySection> Repositories { get; init; }

    public IReadOnlyList<GroupSettings> Groups { get; init; } = [];

    public IReadOnlyList<RelationshipSettings> Relationships { get; init; } = [];

    public IReadOnlyList<ScheduleSettings> Schedules { get; init; } = [];

    public IReadOnlyList<ContextServerSettings> ContextServers { get; init; } = [];

    public IReadOnlyList<AlertSourceSettings> AlertSources { get; init; } = [];

    public IReadOnlyList<PublishTargetSettings> PublishTargets { get; init; } = [];

    public IReadOnlyList<WebhookSettings> Webhooks { get; init; } = [];

    public IReadOnlyList<NotificationSettings> Notifications { get; init; } = [];
}

public sealed record RepositorySection
{
    public required RepositoryId Id { get; init; }

    public required SourceSettings Source { get; init; }

    public string? Branch { get; init; }

    public IReadOnlyList<string>? Profiles { get; init; }

    /// <summary>Added to the inherited list: a repository cannot include again what was excluded above.</summary>
    public IReadOnlyList<string>? Exclude { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public TestSettings? Tests { get; init; }

    public RepairSettings? Repair { get; init; }
}
