using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Levante.AuditMesh.Host.Access;

/// <summary>Checks <c>Authorization: Bearer</c> against the configured hashes and builds the access context of the request.</summary>
internal sealed class AccessTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AccessOptions> access)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AccessToken";
    private const string Bearer = "Bearer ";
    private const int MaxTokenLength = 512;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var presented = header[Bearer.Length..].Trim();
        if (presented.Length is 0 or > MaxTokenLength || Find(presented) is not { } token)
        {
            return Task.FromResult(AuthenticateResult.Fail("The access token is not valid."));
        }

        Context.Items[typeof(AccessContext)] = new AccessContext
        {
            Actor = token.Name,
            Role = token.Role,
            Channel = Request.Path.StartsWithSegments("/mcp") ? AccessChannel.Mcp : AccessChannel.Rest,
            Grants = [.. token.Workspaces.Select(static grant => new WorkspaceGrant
            {
                Workspace = WorkspaceId.Parse(grant.Id),
                Repositories = grant.Repositories.Count == 0
                    ? null
                    : grant.Repositories.Select(RepositoryId.Parse).ToHashSet(),
            })],
        };
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, token.Name)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    private AccessOptions.TokenOptions? Find(string presented)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        AccessOptions.TokenOptions? found = null;

        // Every hash is compared in constant time and without an early exit.
        foreach (var token in access.Value.Tokens)
        {
            if (CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(token.Sha256)))
            {
                found = token;
            }
        }

        return found is { ExpiresAt: { } expiry } && expiry <= TimeProvider.GetUtcNow() ? null : found;
    }
}
