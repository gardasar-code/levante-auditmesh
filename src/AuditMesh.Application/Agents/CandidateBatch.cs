using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>Answer to an analysis, version 1. The JSON schema for the agent is made from these types.</summary>
public sealed record CandidateBatch
{
    public const int CurrentVersion = 1;

    public required int SchemaVersion { get; init; }

    /// <summary>
    /// What was looked at before the conclusion. It stands first, because an answer is written from the beginning to the end: a model that is held to a
    /// schema has no other place to think, and without one it says "nothing" at once.
    /// </summary>
    public IReadOnlyList<Consideration> Considered { get; init; } = [];

    /// <summary>Can be empty.</summary>
    public required IReadOnlyList<CandidateStatement> Candidates { get; init; }

    public IReadOnlyList<string> OpenQuestions { get; init; } = [];

    public IReadOnlyList<NotInspected> NotInspected { get; init; } = [];
}

/// <summary>A note of the agent. It is an opinion and never evidence.</summary>
public sealed record Consideration
{
    public required string Path { get; init; }

    public required string Symbol { get; init; }

    public required string Suspicion { get; init; }

    /// <summary>What following the code showed.</summary>
    public required string Result { get; init; }
}

public sealed record NotInspected
{
    public required string Path { get; init; }

    public required string Reason { get; init; }
}

public sealed record CandidateStatement
{
    /// <summary>One of <see cref="RuleCatalog"/>.</summary>
    public required string Rule { get; init; }

    public required string Title { get; init; }

    public required Severity Severity { get; init; }

    public required Confidence Confidence { get; init; }

    public required string RootCause { get; init; }

    public required string Expected { get; init; }

    public required string Observed { get; init; }

    /// <summary>Input, state or order of events.</summary>
    public required string Trigger { get; init; }

    /// <summary>What somebody notices.</summary>
    public required string Impact { get; init; }

    public IReadOnlyList<string> Assumptions { get; init; } = [];

    /// <summary>Objections that were looked for, and why they do not hold.</summary>
    public required IReadOnlyList<string> CounterEvidence { get; init; }

    public required IReadOnlyList<EvidenceClaim> Evidence { get; init; }

    public string? RecommendedVerification { get; init; }
}

/// <summary>A place as an agent names it. It is not trusted.</summary>
public sealed record EvidenceClaim
{
    public required RepositoryId Repository { get; init; }

    public required string Path { get; init; }

    public string? Symbol { get; init; }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }
}

/// <summary>
/// Kinds of defects. The list is closed: the rule is a part of the identity of a finding, and free words would give the same defect
/// a new identity in every run.
/// </summary>
public static class RuleCatalog
{
    private static readonly Dictionary<string, string[]> Rules = new(StringComparer.Ordinal)
    {
        [AuditProfiles.Correctness] =
        [
            "correctness.null-dereference", "correctness.boundary", "correctness.arithmetic", "correctness.date-time", "correctness.serialization",
            "correctness.stale-state", "correctness.wrong-condition", "correctness.other",
        ],
        [AuditProfiles.Reliability] =
        [
            "reliability.lost-update", "reliability.cancellation", "reliability.stale-response", "reliability.retry", "reliability.idempotency",
            "reliability.transaction", "reliability.resource-leak", "reliability.deadlock", "reliability.other",
        ],
        [AuditProfiles.Security] =
        [
            "security.authorization", "security.injection", "security.cross-site-scripting", "security.path-traversal", "security.request-forgery",
            "security.secret-exposure", "security.token-storage", "security.other",
        ],
        [AuditProfiles.Contracts] =
        [
            "contract.response-nullability", "contract.missing-field", "contract.type-mismatch", "contract.package-version", "contract.route",
            "contract.event-schema", "contract.other",
        ],
    };

    public static IReadOnlyList<string> For(string profile) => Rules[profile];

    public static string ProfileOf(string rule) => Rules.First(item => item.Value.Contains(rule)).Key;
}
