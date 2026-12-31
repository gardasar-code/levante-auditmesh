using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Host.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Levante.AuditMesh.Host.Access;

/// <summary>Checks <c>Authorization: Bearer</c> against the configured hashes and builds the access context of the request.</summary>
internal sealed class AccessTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptionsMonitor<AccessOptions> access,
    McpOptions mcp)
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
        if (presented.Length is 0 or > MaxTokenLength || access.GetValid(Logger) is not { } current || Find(current, presented) is not { } token)
        {
            return Task.FromResult(AuthenticateResult.Fail("The access token is not valid."));
        }

        var isMcp = Request.Path.StartsWithSegments(McpExtensions.Path);
        Context.Items[typeof(AccessContext)] = token.ToContext(
            isMcp ? AccessChannel.Mcp : AccessChannel.Rest, isMcp || token.ApprovalTools.Count > 0 ? WriteTools.Grant(mcp, token.Role, token.McpTools) : null);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, token.Name)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    private AccessOptions.TokenOptions? Find(AccessOptions current, string presented)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        AccessOptions.TokenOptions? found = null;

        // Every hash is compared in constant time and without an early exit.
        foreach (var token in current.Tokens)
        {
            if (CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(token.Sha256)))
            {
                found = token;
            }
        }

        return found?.IsExpired(TimeProvider.GetUtcNow()) == true ? null : found;
    }
}
