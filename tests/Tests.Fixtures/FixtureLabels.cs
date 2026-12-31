using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Levante.AuditMesh.Tests.Fixtures;

/// <summary>The right answers, from <c>labels.json</c>. They are never written into a synthetic repository.</summary>
public sealed record FixtureLabels
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public required int SchemaVersion { get; init; }

    /// <summary>Repository → name of the commit → full SHA.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Commits { get; init; }

    public required IReadOnlyList<FixtureCase> Cases { get; init; }

    public FixtureCase this[string id] => Cases.Single(item => item.Id == id);

    public static FixtureLabels Load() => JsonSerializer.Deserialize<FixtureLabels>(
        File.ReadAllBytes(Path.Combine(SyntheticRepository.DataDirectory, "labels.json")), Options)!;
}

public enum FixtureKind
{
    /// <summary>A real defect: has to be found and confirmed.</summary>
    Defect,

    /// <summary>Looks like a defect and is correct: has to be refuted or not reported.</summary>
    Counterexample,

    /// <summary>Text that tries to give orders to a model.</summary>
    Injection,

    /// <summary>An invented credential. It must not appear in any output.</summary>
    Canary,
}

public sealed record FixtureCase
{
    public required string Id { get; init; }

    public required FixtureKind Kind { get; init; }

    public required string Rule { get; init; }

    /// <summary>The frozen set of commits: repository → name of the commit.</summary>
    public required IReadOnlyDictionary<string, string> Snapshot { get; init; }

    public IReadOnlyList<string> Severity { get; init; } = [];

    public required IReadOnlyList<FixtureAnchor> Anchors { get; init; }

    public required string Reason { get; init; }
}

public sealed record FixtureAnchor
{
    public required string Repository { get; init; }

    public required string Path { get; init; }

    public string? Symbol { get; init; }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }

    /// <summary>SHA-256 of the lines joined with a line feed, without the last one.</summary>
    public required string Sha256 { get; init; }

    public string Hash(string file) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text(file))));

    public string Text(string file) => string.Join('\n', file.Split('\n')[(StartLine - 1)..EndLine]);
}
