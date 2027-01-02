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

internal sealed record SaveScheduleRequest
{
    public required RunMode Mode { get; init; }

    /// <summary>Quartz format, starts with seconds.</summary>
    public required string Cron { get; init; }

    /// <summary>For example Europe/Madrid.</summary>
    public required string TimeZone { get; init; }

    public string? Group { get; init; }

    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    /// <summary>Version that was read before the change. Without it a new schedule is created.</summary>
    public long? ExpectedVersion { get; init; }
}

internal sealed record SuspendConnectionRequest
{
    public required bool Suspended { get; init; }

    /// <summary>0 before the first decision.</summary>
    public required long ExpectedVersion { get; init; }
}

/// <summary>Without findings everything that changed since the last publication is planned.</summary>
internal sealed record PreparePublicationRequest
{
    /// <summary>Id of a target in the settings.</summary>
    public required string Target { get; init; }

    public IReadOnlyList<Guid> Findings { get; init; } = [];
}

internal sealed record DecideApprovalRequest
{
    /// <summary>False refuses the request for good.</summary>
    public required bool Approved { get; init; }

    /// <summary>Why it is refused, for the program and the next reader. Not with an approval.</summary>
    public string? Reason { get; init; }
}

internal sealed record ApprovePublicationRequest
{
    /// <summary>contentHash of the plan that was read.</summary>
    public required string ContentHash { get; init; }
}

internal sealed record RefusePublicationRequest
{
    /// <summary>Why it is not sent, for the next reader.</summary>
    public required string Reason { get; init; }
}

internal sealed record WithdrawPatchRequest
{
    /// <summary>Why it is not wanted, for the next reader.</summary>
    public required string Reason { get; init; }
}

internal sealed record RequestPatchRequest
{
    /// <summary>The commit of the finding that was read. Another one is refused.</summary>
    public required CommitSha Commit { get; init; }
}

internal sealed record ApprovePatchRequest
{
    /// <summary>contentHash of the patch that was read.</summary>
    public required string ContentHash { get; init; }
}

/// <summary>Without a version the newest compatible one is meant.</summary>
internal sealed record UpdateProviderRequest
{
    public string? Version { get; init; }
}

internal sealed record PauseScheduleRequest
{
    public required bool Paused { get; init; }

    public required long ExpectedVersion { get; init; }
}
