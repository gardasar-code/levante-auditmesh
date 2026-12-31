using System.Globalization;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Host.Access;

/// <summary>Section "Access". Local mode of ADR-009: a fixed list of access tokens, kept as hashes.</summary>
internal sealed class AccessOptions
{
    public const string Section = "Access";
    public const int SupportedVersion = 1;

    public int Version { get; init; } = SupportedVersion;

    /// <summary>
    /// Local mode has no user management and no TLS, so the Host listens on the loopback interface only. A container has to listen
    /// on all interfaces: there the operator publishes the port on 127.0.0.1 and sets this.
    /// </summary>
    public bool AllowNonLoopback { get; init; }

    public IReadOnlyList<TokenOptions> Tokens { get; init; } = [];

    internal sealed class TokenOptions
    {
        /// <summary>Shown in the audit trail.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>SHA-256 of the token in hexadecimal. The token itself is never in the configuration.</summary>
        public string Sha256 { get; init; } = string.Empty;

        public Role Role { get; init; }

        public DateTimeOffset? ExpiresAt { get; init; }

        public IReadOnlyList<GrantOptions> Workspaces { get; init; } = [];
    }

    internal sealed class GrantOptions
    {
        public string Id { get; init; } = string.Empty;

        /// <summary>Empty means every repository of the workspace.</summary>
        public IReadOnlyList<string> Repositories { get; init; } = [];
    }

    /// <summary>All problems at once, with the place and without the values.</summary>
    public IEnumerable<string> Validate()
    {
        if (Version != SupportedVersion)
        {
            yield return $"{Section}:Version must be {SupportedVersion}.";
        }

        for (var index = 0; index < Tokens.Count; index++)
        {
            var token = Tokens[index];
            var place = string.Create(CultureInfo.InvariantCulture, $"{Section}:Tokens:{index}");
            if (!WorkspaceId.TryParse(token.Name, out _))
            {
                yield return $"{place}:Name must be lowercase letters, digits and hyphens.";
            }

            if (token.Sha256.Length != 64 || !token.Sha256.All(char.IsAsciiHexDigit))
            {
                yield return $"{place}:Sha256 must be 64 hexadecimal characters.";
            }

            if (!Enum.IsDefined(token.Role))
            {
                yield return $"{place}:Role is required.";
            }

            if (token.Workspaces.Any(static grant => !WorkspaceId.TryParse(grant.Id, out _)
                || grant.Repositories.Any(static id => !RepositoryId.TryParse(id, out _))))
            {
                yield return $"{place}:Workspaces has an invalid id.";
            }
        }

        if (Tokens.DistinctBy(static token => token.Name).Count() != Tokens.Count
            || Tokens.DistinctBy(static token => token.Sha256, StringComparer.OrdinalIgnoreCase).Count() != Tokens.Count)
        {
            yield return $"{Section}:Tokens has a repeated name or hash.";
        }
    }
}
