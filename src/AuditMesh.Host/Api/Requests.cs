using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Host.Api;

/// <summary>Without a group and repositories the whole workspace is audited.</summary>
internal sealed record StartRunRequest
{
    public required RunMode Mode { get; init; }

    public string? Group { get; init; }

    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    /// <summary>One of the agents the settings name. It does the analysis; the check stays with the agent of the settings.</summary>
    public AgentChoice? Agent { get; init; }

    /// <summary>A budget below the one in the settings.</summary>
    public int? MaxTokens { get; init; }
}

/// <summary>A decision of a person about a finding.</summary>
internal sealed record TriageRequest
{
    /// <summary>acceptedRisk, falsePositive, suppressed or open.</summary>
    public required FindingStatus Status { get; init; }

    public required string Reason { get; init; }

    /// <summary>Version of the finding that was read before the decision.</summary>
    public required long ExpectedVersion { get; init; }

    /// <summary>End of an accepted risk or of a suppression.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }
}

internal sealed record PauseScheduleRequest
{
    public required bool Paused { get; init; }

    public required long ExpectedVersion { get; init; }
}
