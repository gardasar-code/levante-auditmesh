using System.Security.Cryptography;
using System.Text.Json;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Alerts;

public enum AlertLevel
{
    Note,
    Warning,
    Error,
}

/// <summary>One statement of a tool about one place. It is a hint and proves nothing.</summary>
public sealed record Alert
{
    /// <summary>Set when a run uses it.</summary>
    public string Source { get; init; } = string.Empty;

    public required string Tool { get; init; }

    public required string Rule { get; init; }

    public required AlertLevel Level { get; init; }

    /// <summary>Relative to the root of the repository, with '/'.</summary>
    public required string Path { get; init; }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }

    /// <summary>Text of the tool, shortened and without credentials.</summary>
    public required string Message { get; init; }

    /// <summary>Two alerts with the same identity say the same.</summary>
    internal (string, string, string, int, int) Identity => (Tool, Rule, Path, StartLine, EndLine);
}

/// <summary>Alerts as they are stored.</summary>
public sealed record AlertSet
{
    public const int CurrentVersion = 1;

    public const string MediaType = "application/vnd.levante.auditmesh.alerts+json";

    public required int SchemaVersion { get; init; }

    public required RepositoryId Repository { get; init; }

    public required IReadOnlyList<Alert> Alerts { get; init; }

    public byte[] Write() => JsonSerializer.SerializeToUtf8Bytes(this, AuditMeshJson.Options);

    /// <returns>Null when the file is gone or is not what was stored.</returns>
    public static AlertSet? Read(byte[]? content, string sha256) =>
        content is not null && Convert.ToHexStringLower(SHA256.HashData(content)) == sha256 ? JsonSerializer.Deserialize<AlertSet>(content, AuditMeshJson.Options) : null;
}
