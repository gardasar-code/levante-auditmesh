using System.Globalization;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Host.Mcp;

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

    /// <summary>Tokens of an authorization server. They open only /mcp. Null: they are not accepted.</summary>
    public OAuthOptions? OAuth { get; init; }

    internal abstract class PrincipalOptions
    {
        /// <summary>Shown in the audit trail.</summary>
        public string Name { get; init; } = string.Empty;

        public Role Role { get; init; }

        public DateTimeOffset? ExpiresAt { get; init; }

        public IReadOnlyList<GrantOptions> Workspaces { get; init; } = [];

        /// <summary>Tools of MCP that change something, given one by one. The role has to allow them too.</summary>
        public IReadOnlyList<string> McpTools { get; init; } = [];

        /// <summary>
        /// Those of McpTools that need the yes of a person for each call (ADR-028). It makes the token one of a program: also in REST it can
        /// change only what its tools change.
        /// </summary>
        public IReadOnlyList<string> ApprovalTools { get; init; } = [];

        public bool IsExpired(DateTimeOffset now) => ExpiresAt <= now;

        public AccessContext ToContext(AccessChannel channel, IReadOnlySet<string>? commands) => new()
        {
            Actor = Name,
            Role = Role,
            Channel = channel,
            AllowedCommands = commands,
            ApprovedCommands = ApprovalTools.Select(static tool => WriteTools.Commands[tool].Command).ToHashSet(),
            Grants = [.. Workspaces.Select(static grant => new WorkspaceGrant
            {
                Workspace = WorkspaceId.Parse(grant.Id),
                Repositories = grant.Repositories.Count == 0 ? null : grant.Repositories.Select(RepositoryId.Parse).ToHashSet(),
            })],
        };
    }

    internal sealed class TokenOptions : PrincipalOptions
    {
        /// <summary>SHA-256 of the token in hexadecimal. The token itself is never in the configuration.</summary>
        public string Sha256 { get; init; } = string.Empty;
    }

    internal sealed class OAuthOptions
    {
        /// <summary>Address of the authorization server. Its signing keys are read from its discovery document.</summary>
        public string Authority { get; init; } = string.Empty;

        /// <summary>Public address of /mcp. A token has to be issued for exactly this audience.</summary>
        public string Resource { get; init; } = string.Empty;

        /// <summary>Whoever is not listed has no access, even with a valid token.</summary>
        public IReadOnlyList<OAuthPrincipalOptions> Principals { get; init; } = [];
    }

    internal sealed class OAuthPrincipalOptions : PrincipalOptions
    {
        /// <summary>Claim "sub" of the token. Names and addresses can be given to somebody else, this one cannot.</summary>
        public string Subject { get; init; } = string.Empty;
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
            foreach (var problem in Validate(token, place))
            {
                yield return problem;
            }

            if (token.Sha256.Length != 64 || !token.Sha256.All(char.IsAsciiHexDigit))
            {
                yield return $"{place}:Sha256 must be 64 hexadecimal characters.";
            }
        }

        if (Tokens.DistinctBy(static token => token.Name).Count() != Tokens.Count
            || Tokens.DistinctBy(static token => token.Sha256, StringComparer.OrdinalIgnoreCase).Count() != Tokens.Count)
        {
            yield return $"{Section}:Tokens has a repeated name or hash.";
        }

        foreach (var problem in OAuth is null ? [] : Validate(OAuth))
        {
            yield return problem;
        }
    }

    private IEnumerable<string> Validate(OAuthOptions oauth)
    {
        const string Place = $"{Section}:OAuth";
        if (!IsAddress(oauth.Authority))
        {
            yield return $"{Place}:Authority must be an https address.";
        }

        if (!IsAddress(oauth.Resource))
        {
            yield return $"{Place}:Resource must be the https address of /mcp.";
        }

        for (var index = 0; index < oauth.Principals.Count; index++)
        {
            var principal = oauth.Principals[index];
            var item = string.Create(CultureInfo.InvariantCulture, $"{Place}:Principals:{index}");
            foreach (var problem in Validate(principal, item))
            {
                yield return problem;
            }

            if (string.IsNullOrWhiteSpace(principal.Subject))
            {
                yield return $"{item}:Subject is required.";
            }
        }

        // One name for two callers would mix them in the audit trail and share their idempotency keys.
        if (oauth.Principals.Select(static item => item.Name).Concat(Tokens.Select(static item => item.Name)).GroupBy(static name => name).Any(static group => group.Count() > 1)
            || oauth.Principals.DistinctBy(static item => item.Subject).Count() != oauth.Principals.Count)
        {
            yield return $"{Place}:Principals has a repeated name or subject.";
        }
    }

    private static IEnumerable<string> Validate(PrincipalOptions principal, string place)
    {
        if (!WorkspaceId.TryParse(principal.Name, out _))
        {
            yield return $"{place}:Name must be lowercase letters, digits and hyphens.";
        }

        if (!Enum.IsDefined(principal.Role))
        {
            yield return $"{place}:Role is required.";
        }

        if (principal.Workspaces.Any(static grant => !WorkspaceId.TryParse(grant.Id, out _)
            || grant.Repositories.Any(static id => !RepositoryId.TryParse(id, out _))))
        {
            yield return $"{place}:Workspaces has an invalid id.";
        }

        if (!principal.McpTools.All(WriteTools.Commands.ContainsKey))
        {
            yield return $"{place}:McpTools can have {string.Join(", ", WriteTools.Commands.Keys)}.";
        }

        if (principal.ApprovalTools.Except(principal.McpTools).Any())
        {
            yield return $"{place}:ApprovalTools can have only what is in McpTools.";
        }
    }

    /// <summary>Without TLS only on this machine.</summary>
    public static bool IsAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri is { UserInfo: "", Query: "", Fragment: "" }
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
}
