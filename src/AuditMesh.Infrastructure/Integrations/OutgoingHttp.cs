using System.Globalization;
using System.Net;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Infrastructure.Integrations;

/// <summary>
/// Requests to servers the operator allowed. The address is checked after the name is resolved and used as it was checked. Redirects,
/// proxies and cookies are off, and the identifiers of our traces stay here.
/// </summary>
internal sealed class OutgoingHttp(IntegrationOptions options) : IDisposable
{
    private readonly HttpMessageInvoker _public = Create(privateHost: false);
    private readonly HttpMessageInvoker _private = Create(privateHost: true);

    /// <exception cref="PublishException">The server is not allowed, did not answer or asks to wait.</exception>
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var address = request.RequestUri!;
        var isPrivate = options.PrivateHosts.Contains(address.Authority, StringComparer.OrdinalIgnoreCase);
        if (!isPrivate && !options.AllowedHosts.Contains(address.Authority, StringComparer.OrdinalIgnoreCase))
        {
            throw new PublishException(PublishFailure.Refused, "The server is not in the list of allowed ones (Integrations:AllowedHosts).");
        }

        if (!isPrivate && address.Scheme != Uri.UriSchemeHttps)
        {
            throw new PublishException(PublishFailure.Refused, "Only servers of the own network can use http (Integrations:PrivateHosts).");
        }

        HttpResponseMessage response;
        try
        {
            response = await (isPrivate ? _private : _public).SendAsync(request, ct);
        }
        catch (HttpRequestException exception) when (exception.InnerException is AddressRefusedException)
        {
            throw new PublishException(PublishFailure.Refused, "The name of the server leads to an address that is not allowed.");
        }
        catch (HttpRequestException)
        {
            throw new PublishException(PublishFailure.Unavailable, "The server cannot be reached.");
        }

        if (Judge(response) is not { } problem)
        {
            return response;
        }

        response.Dispose();
        throw problem;
    }

    public void Dispose()
    {
        _public.Dispose();
        _private.Dispose();
    }

    /// <summary>The text of an answer is never repeated: it can hold what was sent.</summary>
    private static PublishException? Judge(HttpResponseMessage response)
    {
        var code = (int)response.StatusCode;
        if (response.StatusCode == HttpStatusCode.Forbidden && (response.Headers.RetryAfter is not null || Read(response, "x-ratelimit-remaining") == 0))
        {
            // This is how GitHub asks to wait.
            return new PublishException(PublishFailure.Limited, "The server asks to wait.", WaitOf(response));
        }

        return response.StatusCode switch
        {
            _ when code is >= 200 and < 300 => null,
            HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable => new PublishException(PublishFailure.Limited, "The server asks to wait.", WaitOf(response)),
            _ when code >= 500 || response.StatusCode == HttpStatusCode.RequestTimeout => new PublishException(PublishFailure.Unavailable, $"The server failed with {code}."),
            HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity =>
                new PublishException(PublishFailure.Invalid, $"The server does not accept the content ({code})."),
            _ when code is >= 300 and < 400 => new PublishException(PublishFailure.Refused, "The server answered with a redirect."),
            HttpStatusCode.NotFound or HttpStatusCode.Gone => new PublishException(PublishFailure.Missing, $"There is nothing at this address, or the credential cannot see it ({code})."),
            HttpStatusCode.Unauthorized => new PublishException(PublishFailure.Refused, "The server does not accept the credential (401)."),
            HttpStatusCode.Forbidden => new PublishException(PublishFailure.Refused, "The credential has no right to do this (403)."),
            _ => new PublishException(PublishFailure.Refused, $"The server refused the request ({code})."),
        };
    }

    private static TimeSpan? WaitOf(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } => date - DateTimeOffset.UtcNow,
        _ when Read(response, "x-ratelimit-reset") is { } reset and > 0 and < 253_402_300_800 => DateTimeOffset.FromUnixTimeSeconds(reset) - DateTimeOffset.UtcNow,
        _ => null,
    };

    private static long? Read(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out var values) && long.TryParse(values.First(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static HttpMessageInvoker Create(bool privateHost) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        MaxResponseHeadersLength = 32,
        // A name can move to another server.
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ActivityHeadersPropagator = null,
        ConnectCallback = async (context, ct) => await GuardedSocket.ConnectAsync(context.DnsEndPoint, privateHost, ct),
    });
}
