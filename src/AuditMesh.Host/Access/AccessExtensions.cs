using Levante.AuditMesh.Application.Access;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Levante.AuditMesh.Host.Access;

internal static class AccessExtensions
{
    /// <summary>A request is a command with a few fields.</summary>
    private const int MaxRequestBytes = 256 * 1024;

    public static void AddAccess(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<AccessOptions>()
            // An unknown key stops the start. It is often a mistyped restriction or a token pasted as plain text.
            .Bind(builder.Configuration.GetSection(AccessOptions.Section), static bind => bind.ErrorOnUnknownConfiguration = true)
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<AccessOptions>, Validator>();

        builder.Services.AddAuthentication(AccessTokenHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, AccessTokenHandler>(AccessTokenHandler.SchemeName, null);

        // A new endpoint is closed until it says otherwise.
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        builder.AddMcpAccess();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(static services =>
            services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Items[typeof(AccessContext)] as AccessContext
            ?? throw new InvalidOperationException("The request is not authenticated."));

        builder.WebHost.ConfigureKestrel(static server => server.Limits.MaxRequestBodySize = MaxRequestBytes);
        builder.WebHost.ConfigureKestrel(static server => server.ConfigureEndpointDefaults(endpoint =>
        {
            var allowed = endpoint.ApplicationServices.GetRequiredService<IOptions<AccessOptions>>().Value.AllowNonLoopback;
            if (!allowed && endpoint.IPEndPoint is { } address && !System.Net.IPAddress.IsLoopback(address.Address))
            {
                throw new InvalidOperationException(
                    $"Local access mode listens on the loopback interface only, not on {address}. "
                    + $"Set {AccessOptions.Section}:{nameof(AccessOptions.AllowNonLoopback)} if the port is protected in another way.");
            }
        }));
    }

    private sealed class Validator : IValidateOptions<AccessOptions>
    {
        public ValidateOptionsResult Validate(string? name, AccessOptions options)
        {
            var errors = options.Validate().ToList();
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
    }
}
