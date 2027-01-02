using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Reports;

/// <summary>
/// The result of one run, version 1. It is written once and does not change with later decisions. It says what was not checked in the
/// same place as what was found: without it an empty list would look like a promise.
/// </summary>
public sealed record RunReport
{
    public const int CurrentVersion = 1;
    public const int MaxUndecided = 100;
    public const string JsonMediaType = "application/vnd.auditmesh.report+json";
    public const string MarkdownMediaType = "text/markdown";

    public required int SchemaVersion { get; init; }

    /// <summary>Version of AuditMesh.</summary>
    public required string ProductVersion { get; init; }

    public required Guid RunId { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required RunMode Mode { get; init; }

    public required RunTrigger Trigger { get; init; }

    public required string RequestedBy { get; init; }

    /// <summary>
    /// Number of the pull or merge request. Then only units with changed files were looked at, "new" was not known before, and "resolved"
    /// would be fixed by the change.
    /// </summary>
    public int? Proposal { get; init; }

    /// <summary>Hash of the settings the run used.</summary>
    public required string ConfigurationHash { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset GeneratedAt { get; init; }

    /// <summary>Null when everything planned was checked. It does not mean that there are no defects.</summary>
    public required string? Incomplete { get; init; }

    public required IReadOnlyList<SnapshotView> Snapshots { get; init; }

    /// <summary>The most severe first.</summary>
    public required IReadOnlyList<ReportFinding> Findings { get; init; }

    /// <summary>Statements the check could neither confirm nor refute, the most severe first. They are not findings. The coverage has their number.</summary>
    public IReadOnlyList<RunStatementView> Undecided { get; init; } = [];

    public required CoverageView Coverage { get; init; }

    public required LinkCounts Links { get; init; }

    public required IReadOnlyList<UsageView> Usage { get; init; }

    /// <summary>What the settings of the audit asked for. A provider does not always say which model answered.</summary>
    public IReadOnlyList<AgentChoice> Agents { get; init; } = [];

    /// <summary>What external sources were asked. Their answers prove nothing.</summary>
    public required IReadOnlyList<ContextView> Context { get; init; }

    /// <summary>Results of static analysis tools. They are hints for the agents and prove nothing.</summary>
    public IReadOnlyList<AlertUseView> Alerts { get; init; } = [];

    /// <summary>Contracts whose descriptions differ in a way that can break a consumer. It is what a program found and not a finding.</summary>
    public IReadOnlyList<ReportContract> Contracts { get; init; } = [];

    /// <summary>Evidence files the report refers to.</summary>
    public required IReadOnlyList<ReportArtifact> Artifacts { get; init; }
}

/// <param name="Consumer">Null: nobody in the audit uses it.</param>
/// <param name="Provider">Who offers it.</param>
/// <param name="Type">Kind of the contract.</param>
/// <param name="Contract">Its name.</param>
/// <param name="Comparison">Both descriptions and the difference.</param>
public sealed record ReportContract(RepositoryId? Consumer, RepositoryId? Provider, ContractType Type, string Contract, ContractComparison Comparison)
{
    public const int MaxCount = 100;

    /// <summary>The worst first. The graph of the audit has all of them.</summary>
    public static IReadOnlyList<ReportContract> From(IReadOnlyList<GraphEdge> edges) =>
    [
        .. edges.SelectMany(static edge => edge.Comparisons.Select(item => new ReportContract(edge.Consumer, edge.Provider, edge.Type, edge.Contract, item)))
            .Where(static item => item.Comparison.Result >= Compatibility.Unknown)
            .OrderByDescending(static item => item.Comparison.Result).ThenBy(static item => item.Consumer is null)
            .ThenBy(static item => item.Contract, StringComparer.Ordinal).ThenBy(static item => item.Consumer?.Value, StringComparer.Ordinal)
            .Take(MaxCount),
    ];
}

public enum FindingChange
{
    /// <summary>Confirmed for the first time.</summary>
    New,

    /// <summary>Confirmed again.</summary>
    Known,
    Regressed,
    Resolved,

    /// <summary>An accepted risk or a suppression has ended.</summary>
    Reopened,
}

public sealed record ReportFinding(FindingChange Change, FindingView Finding, StatementView Statement)
{
    /// <summary>Tool and rule of alerts at the same place. The finding does not rest on them.</summary>
    public IReadOnlyList<string> Alerts { get; init; } = [];
}

/// <param name="Current">Links that were analyzed.</param>
/// <param name="ConsumerOlder">The consumer is pinned to an older package.</param>
/// <param name="Weak">Only the route fits.</param>
/// <param name="Unknown">A side or the version is not known.</param>
/// <param name="WithoutConsumer">Offered contracts that nobody in the audit is known to use. They are not among the others.</param>
public sealed record LinkCounts(int Current, int ConsumerOlder, int Weak, int Unknown, int WithoutConsumer = 0)
{
    public static LinkCounts From(IReadOnlyList<GraphEdge> edges)
    {
        var links = edges.Where(static edge => edge.Consumer is not null).ToList();
        var current = links.Count(static edge => edge.IsCurrent);
        var older = links.Count(static edge => edge.Strength == EdgeStrength.Strong && edge.WaitsForUpgrade);
        var weak = links.Count(static edge => edge.Strength == EdgeStrength.Weak);
        return new LinkCounts(current, older, weak, links.Count - current - older - weak, edges.Count - links.Count);
    }
}

/// <param name="Sha256">Address of the file and the hash of its content.</param>
/// <param name="MediaType">Kind of the content.</param>
/// <param name="Size">In bytes.</param>
/// <param name="ExpiresAt">When it can be deleted.</param>
public sealed record ReportArtifact(string Sha256, string MediaType, long Size, DateTimeOffset ExpiresAt);
