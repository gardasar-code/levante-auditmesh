using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>
/// The state of a workspace in numbers. Every number is counted with the filter of a list, so the list with the same filter has exactly
/// as many items.
/// </summary>
public sealed record OverviewView
{
    /// <summary>Beginning of the period.</summary>
    public required DateTimeOffset Since { get; init; }

    /// <summary>Audits that are not finished, whenever they were created, and finished ones created in the period.</summary>
    public required IReadOnlyList<RunCount> Runs { get; init; }

    /// <summary>All findings, not only those of the period. Combinations without findings are left out.</summary>
    public required IReadOnlyList<FindingCount> Findings { get; init; }

    /// <summary>Findings that are open or have returned and that no person has decided about.</summary>
    public int Undecided { get; init; }

    /// <summary>Findings with a repair that an administrator can allow now.</summary>
    public int RepairsWaiting { get; init; }

    /// <summary>Findings whose accepted risk or suppression ends before <see cref="EndingBefore"/>, or has ended and waits for the next audit.</summary>
    public int DecisionsEnding { get; init; }

    public DateTimeOffset? EndingBefore { get; init; }

    public required FindingChanges Changes { get; init; }

    public required RepositoryCounts Repositories { get; init; }

    /// <summary>Units of the last finished audit of every repository.</summary>
    public required UnitCounts Units { get; init; }

    /// <summary>The last audit in which everything planned was checked.</summary>
    public required RunView? LastComplete { get; init; }

    public required UsageTotals Usage { get; init; }
}

public sealed record RunCount(RunStatus Status, int Count);

public sealed record FindingCount(FindingStatus Status, Severity Severity, int Count);

/// <param name="New">Seen for the first time in the period.</param>
/// <param name="Resolved">Resolved now, since a moment in the period.</param>
/// <param name="Regressed">Returned and still there, since a moment in the period.</param>
public sealed record FindingChanges(int New, int Resolved, int Regressed);

public sealed record RepositoryCounts(int Total, int Complete, int Incomplete, int Unknown);

/// <summary>Calls of agents in the period. Tokens are null when no provider reported any.</summary>
public sealed record UsageTotals(int Calls, int CallsWithoutUsage, long? InputTokens, long? OutputTokens);

public enum RepositoryCoverage
{
    /// <summary>There is no finished audit the caller can see.</summary>
    Unknown,

    /// <summary>The last audit did not check everything it had planned.</summary>
    Incomplete,

    /// <summary>The last audit checked everything it had planned. It does not mean that there are no defects.</summary>
    Complete,
}

public sealed record RepositoryState
{
    public required RepositoryId Id { get; init; }

    public required string Branch { get; init; }

    /// <summary>Empty: every profile that fits.</summary>
    public required IReadOnlyList<string> Profiles { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    public required RepositoryCoverage Coverage { get; init; }

    /// <summary>
    /// The last audit of its source with results. One that was stopped or failed checked nothing for good, so it is here only when there is no
    /// other. An audit of the links alone does not count.
    /// </summary>
    public required RepositoryAudit? Last { get; init; }

    /// <summary>A newer audit that ended without results. Null: there is none.</summary>
    public WithoutResults? Later { get; init; }

    /// <summary>The last audit that looked at it together with others. Only such an audit knows links.</summary>
    public Guid? LinksRunId { get; init; }

    /// <summary>The last one that checked everything it had planned.</summary>
    public required RepositoryAudit? LastComplete { get; init; }

    /// <summary>Findings that are open or have returned.</summary>
    public required int OpenFindings { get; init; }
}

/// <param name="RunId">The audit.</param>
/// <param name="Status">Stopped or failed.</param>
/// <param name="FinishedAt">When it ended.</param>
public sealed record WithoutResults(Guid RunId, RunStatus Status, DateTimeOffset? FinishedAt);

/// <param name="RunId">The audit.</param>
/// <param name="Mode">Whether everything was looked at or only changes.</param>
/// <param name="Status">Result of the whole audit.</param>
/// <param name="FinishedAt">When it ended.</param>
/// <param name="Commit">Null: the source could not be read.</param>
/// <param name="Units">Units of this repository.</param>
/// <param name="FilesNotAnalyzed">Files of this repository that no profile looked at.</param>
/// <param name="Elsewhere">Units without a result here whose same content another audit checked.</param>
public sealed record RepositoryAudit(Guid RunId, RunMode Mode, RunStatus Status, DateTimeOffset? FinishedAt, CommitSha? Commit, UnitCounts Units, int FilesNotAnalyzed, int Elsewhere = 0);
