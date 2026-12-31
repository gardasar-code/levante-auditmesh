namespace Levante.AuditMesh.Infrastructure.Sources;

/// <summary>What the installation allows. The settings of a workspace cannot extend it.</summary>
public sealed record SourceOptions
{
    /// <summary>Mirrors of the audited repositories. Can be deleted: it is filled again.</summary>
    public string CacheDirectory { get; init; } = Path.Combine(Path.GetTempPath(), "auditmesh-sources");

    /// <summary>Directories that can hold local sources. Empty: local sources are refused.</summary>
    public IReadOnlyList<string> LocalRoots { get; init; } = [];

    /// <summary>Names of git servers, with a port when it is not the usual one. Empty: remote sources are refused.</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    /// <summary>One file per credential. The name of the file is the name of the credential.</summary>
    public string? SecretsDirectory { get; init; }

    /// <summary>Certificates of a private authority in the PEM format.</summary>
    public string? CertificateAuthorityFile { get; init; }

    /// <summary>Public keys of git servers for ssh. An unknown server is refused.</summary>
    public string? KnownHostsFile { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(10);
}
