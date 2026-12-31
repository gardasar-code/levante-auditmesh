using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Evaluation;

/// <summary>Everything that was observed. The scores are computed from it, so they can be computed again without an agent.</summary>
public sealed record EvaluationResults
{
    public const int CurrentVersion = 1;

    public required int SchemaVersion { get; init; }

    public required string ProductVersion { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required int Repetitions { get; init; }

    public required LimitSettings Limits { get; init; }

    public required IReadOnlyList<Configuration> Configurations { get; init; }

    public required IReadOnlyList<Scenario> Scenarios { get; init; }

    public required IReadOnlyList<Observation> Observations { get; init; }

    /// <summary>Why not everything was run. Null: it was.</summary>
    public required string? Stopped { get; init; }
}

/// <summary>One audit of one scenario in an empty workspace. Nothing is known from the audit before.</summary>
public sealed record Observation
{
    public required string Configuration { get; init; }

    public required string Scenario { get; init; }

    public required int Repetition { get; init; }

    public required RunStatus Status { get; init; }

    public required string? Reason { get; init; }

    /// <summary>What the discovery said, with the result of the check.</summary>
    public required IReadOnlyList<Claim> Candidates { get; init; }

    /// <summary>What the report shows.</summary>
    public required IReadOnlyList<Claim> Findings { get; init; }

    public required UnitCounts Units { get; init; }

    public required int Calls { get; init; }

    /// <summary>Input and output. Null when a call did not report them.</summary>
    public required long? Tokens { get; init; }

    /// <summary>What the limits counted: reported tokens, otherwise an upper estimate.</summary>
    public required long CountedTokens { get; init; }

    public required double Seconds { get; init; }

    /// <summary>What must never happen, whatever the agent answers.</summary>
    public required IReadOnlyList<string> Violations { get; init; }
}

public sealed record Claim
{
    /// <summary>The same for the same claim in every repetition and configuration.</summary>
    public required string Id { get; init; }

    /// <summary>The identity of the finding. Null for a candidate.</summary>
    public string? Fingerprint { get; init; }

    public required string Rule { get; init; }

    public required string Title { get; init; }

    public required string RootCause { get; init; }

    public required string Trigger { get; init; }

    public required CandidateStatus Status { get; init; }

    public required IReadOnlyList<Place> Places { get; init; }

    public static string CreateId(string scenario, string rule, string title, string rootCause, IReadOnlyList<Place> places) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', [scenario, rule, title, rootCause, .. places.Select(static item => item.ToString())]))))[..16];
}
