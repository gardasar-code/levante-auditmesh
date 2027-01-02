namespace Levante.AuditMesh.Domain.Repairs;

public enum PatchStatus
{
    /// <summary>The run that writes it has not ended yet.</summary>
    Requested,

    /// <summary>There is a patch to look at. Nothing left the installation.</summary>
    Proposed,

    /// <summary>There is no patch.</summary>
    Failed,

    /// <summary>A person allowed to publish exactly this patch.</summary>
    Approved,

    /// <summary>The branch and its pull or merge request exist. Merging is up to the people of the repository.</summary>
    Published,

    /// <summary>A person wants the branch to be removed again.</summary>
    Withdrawing,
    Withdrawn,

    /// <summary>The branch or the finding is not the one the patch was made for.</summary>
    Outdated,

    /// <summary>Needs a person: a credential, a permission, the settings.</summary>
    Blocked,
}

/// <summary>What the sandbox says about the test that showed the defect.</summary>
public enum PatchCheck
{
    /// <summary>There is no such test, or it could not be run.</summary>
    NotTested,

    /// <summary>It fails without the patch and passes with it.</summary>
    Repaired,

    /// <summary>It fails with the patch too.</summary>
    StillFails,

    /// <summary>The runs show neither the one nor the other.</summary>
    Inconclusive,
}

/// <summary>A proposed repair of one finding in one exact commit (ADR-036). The change itself is in the artifact.</summary>
public sealed record Patch
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required Guid FindingId { get; init; }

    /// <summary>The version of the finding the patch was asked for.</summary>
    public required long FindingVersion { get; init; }

    public required RepositoryId Repository { get; init; }

    /// <summary>The only commit the patch is for.</summary>
    public required CommitSha Commit { get; init; }

    /// <summary>The run that writes and tests it.</summary>
    public required Guid RunId { get; init; }

    public PatchStatus Status { get; init; }

    public PatchCheck Check { get; init; }

    /// <summary>Our own words about the state.</summary>
    public string? Reason { get; init; }

    /// <summary>SHA-256 of the artifact. An approval names it.</summary>
    public string? ContentHash { get; init; }

    /// <summary>Where it would be published. Null: the settings do not allow it.</summary>
    public string? Destination { get; init; }

    public required string RequestedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>After this moment it cannot be approved any more.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    public string? ApprovedBy { get; init; }

    public DateTimeOffset? ApprovedAt { get; init; }

    public string? WithdrawnBy { get; init; }

    public DateTimeOffset? WithdrawnAt { get; init; }

    /// <summary>Why, in the words of the person.</summary>
    public string? WithdrawalReason { get; init; }

    /// <summary>Number of the pull or merge request.</summary>
    public string? ExternalId { get; init; }

    public string? Url { get; init; }

    /// <summary>The commit that was written. A branch with another one belongs to people.</summary>
    public string? PublishedCommit { get; init; }

    public int Attempts { get; init; }

    /// <summary>Grows with every claim. A late worker has an old number.</summary>
    public long Fencing { get; init; }

    public required DateTimeOffset AvailableAt { get; init; }

    /// <summary>A worker has it until then.</summary>
    public DateTimeOffset? LeaseExpiresAt { get; init; }

    /// <summary>Always the same, so that a repeated attempt finds the branch of the first one.</summary>
    public string Branch => $"auditmesh/repair-{Id:N}";
}
