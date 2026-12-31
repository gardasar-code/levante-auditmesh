using System.Security.Claims;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Host.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore.Authentication;

namespace Levante.AuditMesh.Host.Access;

/// <summary>
/// The Host as a protected resource of OAuth, only for /mcp (ADR-020). The authorization server says who calls; what they may do is in
/// the settings of this installation.
/// </summary>
internal static partial class McpAccessExtensions
{
    public const string ReadScope = "auditmesh:read";
    public const string WriteScope = "auditmesh:write";

    /// <summary>Policy of the endpoint /mcp.</summary>
    public const string McpPolicy = "Mcp";

    private const string Selector = "McpAccess";

    public static void AddMcpAccess(this WebApplicationBuilder builder)
    {
        var oauth = builder.Configuration.GetSection(AccessOptions.Section).Get<AccessOptions>()?.OAuth;
        var authentication = builder.Services.AddAuthentication().AddPolicyScheme(Selector, null, scheme =>
        {
            scheme.ForwardDefaultSelector = context => oauth is not null && IsJwt(context.Request) ? JwtBearerDefaults.AuthenticationScheme : AccessTokenHandler.SchemeName;
            scheme.ForwardChallenge = oauth is null ? null : McpAuthenticationDefaults.AuthenticationScheme;
        });
        builder.Services.AddAuthorizationBuilder().AddPolicy(McpPolicy, new AuthorizationPolicyBuilder(Selector).RequireAuthenticatedUser().Build());
        if (oauth is null)
        {
            return;
        }

        authentication.AddJwtBearer(jwt =>
        {
            jwt.Authority = oauth.Authority;
            // The validation of the options allows http only on this machine.
            jwt.RequireHttpsMetadata = !oauth.Authority.StartsWith("http:", StringComparison.OrdinalIgnoreCase);
            jwt.BackchannelTimeout = TimeSpan.FromSeconds(10);
            jwt.MapInboundClaims = false;
            jwt.SaveToken = false;
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidAudience = oauth.Resource,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.EcdsaSha256],
                ClockSkew = TimeSpan.FromMinutes(1),
                NameClaimType = ClaimTypes.Name,
            };
            jwt.Events = new JwtBearerEvents { OnTokenValidated = Accept };
        });
        authentication.AddMcp(mcp => mcp.ResourceMetadata = new()
        {
            Resource = oauth.Resource,
            AuthorizationServers = { oauth.Authority },
            ScopesSupported = [ReadScope, WriteScope],
        });
    }

    /// <summary>The settings as they are now, so a removed line works at once. Damaged settings let nobody in.</summary>
    public static AccessOptions? GetValid(this IOptionsMonitor<AccessOptions> access, ILogger logger)
    {
        try
        {
            return access.CurrentValue;
        }
        catch (Exception exception) when (exception is OptionsValidationException or InvalidOperationException)
        {
            // The message of the binder repeats the text it could not read.
            LogDamaged(logger, exception is OptionsValidationException ? exception.Message : "an unknown key or a value of a wrong type");
            return null;
        }
    }

    private static Task Accept(TokenValidatedContext context)
    {
        var services = context.HttpContext.RequestServices;
        var logger = services.GetRequiredService<ILogger<AccessOptions>>();
        var subject = context.Principal?.FindFirstValue("sub");
        var principal = services.GetRequiredService<IOptionsMonitor<AccessOptions>>().GetValid(logger)?.OAuth?.Principals
            .FirstOrDefault(item => item.Subject == subject);
        var scopes = (context.Principal?.FindAll("scope").Concat(context.Principal.FindAll("scp")) ?? [])
            .SelectMany(static claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToHashSet();
        if (principal is null || principal.IsExpired(services.GetRequiredService<TimeProvider>().GetUtcNow()) || !scopes.Contains(ReadScope))
        {
            context.Fail("The token gives no access to this resource.");
            return Task.CompletedTask;
        }

        context.HttpContext.Items[typeof(AccessContext)] = principal.ToContext(
            AccessChannel.Mcp, WriteTools.Grant(services.GetRequiredService<McpOptions>(), principal.Role, scopes.Contains(WriteScope) ? principal.McpTools : []));
        return Task.CompletedTask;
    }

    /// <summary>Only chooses who checks the token. A token of this installation has no dots.</summary>
    private static bool IsJwt(HttpRequest request) => request.Headers.Authorization.ToString().Count(static symbol => symbol == '.') == 2;

    [LoggerMessage(Level = LogLevel.Error, Message = "The section Access was changed and is not valid. Nobody has access: {Problem}")]
    private static partial void LogDamaged(ILogger logger, string problem);
}
