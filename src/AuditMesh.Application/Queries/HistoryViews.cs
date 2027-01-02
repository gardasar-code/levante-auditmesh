using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>What the audits of a period say about one repository.</summary>
public enum PeriodCoverage
{
    /// <summary>It was never checked completely, and no audit finished in the period.</summary>
    None,

    /// <summary>No audit finished in the period. What is known comes from an earlier one.</summary>
    Stale,

    /// <summary>Audits finished in the period, none of them checked everything it had planned.</summary>
    Partial,

    /// <summary>At least one audit of the period checked everything it had planned.</summary>
    Complete,
}

/// <summary>Two periods of the same length, one right after the other.</summary>
public sealed record TrendsView
{
    /// <summary>
    /// Repositories with a complete audit in both periods. The numbers of both periods are about exactly these, otherwise a repository
    /// that was added or not checked would look like a change of quality.
    /// </summary>
    public required IReadOnlyList<RepositoryId> Compared { get; init; }

    public required PeriodView Previous { get; init; }

    public required PeriodView Current { get; init; }

    /// <summary>Every repository the caller sees, in the order of the settings.</summary>
    public required IReadOnlyList<RepositoryPeriods> Repositories { get; init; }

    /// <summary>Both periods in equal steps. Every point is about all repositories of the list.</summary>
    public required IReadOnlyList<TrendPoint> Points { get; init; }
}

/// <param name="From">Beginning.</param>
/// <param name="To">End, which belongs to the next period.</param>
/// <param name="Open">Findings that were open at the end.</param>
/// <param name="New">Seen for the first time in the period.</param>
/// <param name="Resolved">Findings that a check of the source found absent in the period.</param>
/// <param name="Regressed">Findings that returned in the period.</param>
/// <param name="Refuted">Those of <paramref name="Resolved"/> whose code did not change: an earlier confirmation was taken back, nothing was repaired.</param>
public sealed record PeriodView(DateTimeOffset From, DateTimeOffset To, int Open, int New, int Resolved, int Regressed, int Refuted = 0);

public sealed record RepositoryPeriods(RepositoryId Repository, PeriodCoverage Previous, PeriodCoverage Current);

/// <summary>The state at a moment. The three numbers of repositories always have the same sum.</summary>
/// <param name="At">The moment.</param>
/// <param name="Open">Open findings.</param>
/// <param name="Severe">Those of them that are critical or high today.</param>
/// <param name="Fresh">Repositories with a complete audit within the length of a period before the moment.</param>
/// <param name="Stale">Repositories whose last complete audit was earlier.</param>
/// <param name="Unknown">Repositories without a complete audit by then. Their defects are missing in the numbers.</param>
public sealed record TrendPoint(DateTimeOffset At, int Open, int Severe, int Fresh, int Stale, int Unknown);

/// <summary>Two audits, and only what both of them looked at.</summary>
public sealed record RunComparison
{
    public required RunView Base { get; init; }

    public required RunView Run { get; init; }

    /// <summary>Repositories of both audits. Everything below is about them.</summary>
    public required IReadOnlyList<ComparedRepository> Repositories { get; init; }

    public required IReadOnlyList<RepositoryId> OnlyInBase { get; init; }

    public required IReadOnlyList<RepositoryId> OnlyInRun { get; init; }

    public required UnitCounts BaseUnits { get; init; }

    public required UnitCounts Units { get; init; }

    /// <summary>Findings that were open when the audit ended.</summary>
    public required int BaseOpen { get; init; }

    public required int Open { get; init; }

    /// <summary>Findings whose state differs. People and other audits between the two can be the reason too.</summary>
    public required IReadOnlyList<ChangedFinding> Findings { get; init; }

    /// <summary>Findings that were open in the same way when both audits ended. The later one did not have to look at them again.</summary>
    public required RemainingFindings Remaining { get; init; }

    /// <summary>Null: one of the audits ended before it had read the links.</summary>
    public required LinkChanges? Links { get; init; }
}

public sealed record ComparedRepository(RepositoryId Repository, CommitSha? BaseCommit, CommitSha? Commit);

/// <param name="Finding">As it is now.</param>
/// <param name="Before">When the first audit ended. Null: it was not known.</param>
/// <param name="After">When the second one ended.</param>
public sealed record ChangedFinding(FindingView Finding, FindingStatus? Before, FindingStatus After);

/// <param name="Count">All of them.</param>
/// <param name="First">The most severe ones, as they are now. Not more than <see cref="Limit"/>.</param>
public sealed record RemainingFindings(int Count, IReadOnlyList<FindingView> First)
{
    public const int Limit = 50;
}

/// <param name="Added">Only in the second audit.</param>
/// <param name="Removed">Only in the first one.</param>
/// <param name="Changed">In both, but known in another way or with other versions. A moved line is no change.</param>
/// <param name="Same">Number of the others.</param>
/// <param name="NotCompared">Links with a side that is in only one of the audits, or that no repository of one of them offers.</param>
public sealed record LinkChanges(IReadOnlyList<LinkView> Added, IReadOnlyList<LinkView> Removed, IReadOnlyList<ChangedLink> Changed, int Same, int NotCompared);

public sealed record ChangedLink(LinkView Before, LinkView After);
