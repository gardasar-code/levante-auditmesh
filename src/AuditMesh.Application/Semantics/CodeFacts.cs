using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Semantics;

/// <summary>What a compiler knows about one module. It says how the code is connected and nothing about defects.</summary>
public sealed record CodeFacts
{
    public const int CurrentVersion = 1;

    public const string MediaType = "application/vnd.levante.auditmesh.facts+json";

    public required int SchemaVersion { get; init; }

    public required RepositoryId Repository { get; init; }

    public required string Module { get; init; }

    /// <summary>Name and version of the analyzer.</summary>
    public required string Tool { get; init; }

    public required IReadOnlyList<FileFacts> Files { get; init; }

    public byte[] Write() => JsonSerializer.SerializeToUtf8Bytes(this, AuditMeshJson.Options);

    /// <returns>Null when the file is gone or is not what was stored. Facts can always be found again.</returns>
    public static CodeFacts? Read(byte[]? content, string sha256) =>
        content is not null && Convert.ToHexStringLower(SHA256.HashData(content)) == sha256 ? JsonSerializer.Deserialize<CodeFacts>(content, AuditMeshJson.Options) : null;
}

public sealed record FileFacts
{
    public required string Path { get; init; }

    /// <summary>Git id of the content the facts are about.</summary>
    public string ObjectId { get; init; } = string.Empty;

    /// <summary>First line the compiler could not read. The file has no other facts then.</summary>
    public int? BrokenLine { get; init; }

    public IReadOnlyList<MemberFacts> Members { get; init; } = [];

    public IReadOnlyList<NoticeFacts> Notices { get; init; } = [];
}

public sealed record MemberFacts
{
    public required string Name { get; init; }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }

    public FlowFacts Flow { get; init; } = new();

    /// <summary>Code of the repository this member calls or passes on.</summary>
    public IReadOnlyList<PlaceFacts> Calls { get; init; } = [];

    /// <summary>Fields and properties of the repository this member uses.</summary>
    public IReadOnlyList<StateFacts> State { get; init; } = [];
}

/// <summary>Numbers of the statements that decide where the program goes.</summary>
public sealed record FlowFacts(int Branches = 0, int Loops = 0, int Exits = 0, int Awaits = 0, int Catches = 0, int Locks = 0);

/// <param name="Line">Where it is used.</param>
/// <param name="Path">File of the declaration.</param>
/// <param name="Member">Name of the declaration.</param>
public sealed record PlaceFacts(int Line, string Path, string Member);

/// <param name="Line">Where it is used.</param>
/// <param name="Member">Name of the declaration.</param>
/// <param name="Writes">The value is changed there.</param>
/// <param name="InLock">The place is inside of a <c>lock</c> of the same member.</param>
public sealed record StateFacts(int Line, string Member, bool Writes, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool InLock = false);

/// <param name="Line">Where.</param>
/// <param name="Code">Code of the compiler.</param>
/// <param name="Text">Its message.</param>
public sealed record NoticeFacts(int Line, string Code, string Text);
