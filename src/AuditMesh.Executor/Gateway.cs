using System.Net;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Sandbox;
using Microsoft.AspNetCore.Http.Features;

namespace Levante.AuditMesh.Executor;

/// <summary>
/// The only way out of a sandbox: a process in its own container that forwards a few calls to one provider. It replaces the key of the
/// job with the credential, so the sandbox never has the credential, and nobody can use the provider with an account of their own.
/// </summary>
internal sealed class Gateway : IDisposable
{
    public const int Port = 8080;
    public const string Alias = "provider";
    public const string ReadyLine = "ready";
    public const string Variable = "AUDITMESH_GATEWAY";

    private const long MaxRequestBytes = 32 * 1024 * 1024;
    private const int MaxFailureBytes = 64 * 1024;

    // Host and length are set by the client. Everything that can carry an account is removed: only the credential below counts.
    private static readonly HashSet<string> NotForwarded = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Connection", "Keep-Alive", "Transfer-Encoding", "TE", "Trailer", "Upgrade", "Expect", "Cookie",
        "Authorization", "Proxy-Authorization", "X-Api-Key", "Api-Key", "Forwarded", "Via",
    };

    private static readonly HashSet<string> NotReturned = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Transfer-Encoding", "Trailer", "Upgrade", "Set-Cookie", "Proxy-Authenticate",
    };

    private readonly GatewaySettings _settings;
    private readonly HttpClient _http;
    private readonly byte[] _token;
    private int _calls;

    public Gateway(GatewaySettings settings)
    {
        _settings = settings;
        _token = Encoding.UTF8.GetBytes(settings.Token);
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectCallback = (context, ct) => GuardedSocket.ConnectAsync(context.DnsEndPoint, settings.Private, ct),
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static async Task<int> RunAsync()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<GatewaySettings>(Environment.GetEnvironmentVariable(Variable) ?? "null", SandboxJson.Options)
            ?? throw new InvalidOperationException("The gateway is started by the executor only.");
        // The executor stops it. If the executor is gone, the way out closes by itself.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(settings.Seconds));
        using var gateway = new Gateway(settings);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(static server =>
        {
            server.ListenAnyIP(Port);
            server.Limits.MaxRequestBodySize = MaxRequestBytes;
        });
        await using var app = builder.Build();
        app.Run(gateway.HandleAsync);
        await app.StartAsync(deadline.Token);
        Console.WriteLine(ReadyLine);
        await app.WaitForShutdownAsync(deadline.Token);
        return 0;
    }

    public async Task HandleAsync(HttpContext context)
    {
        if (!HasToken(context.Request.Headers))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!HttpMethods.IsPost(context.Request.Method) || !_settings.Paths.Contains(context.Request.Path.Value, StringComparer.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (_settings.Canned is { } canned)
        {
            await context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted);
            if (_settings.SingleCall && canned.Status >= 400)
            {
                await WriteFailureAsync(context, ProviderFailure.Create(canned.Status, null, Encoding.UTF8.GetBytes(canned.Body)));
                return;
            }

            context.Response.StatusCode = canned.Status;
            context.Response.ContentType = canned.ContentType;
            await context.Response.WriteAsync(canned.Body, context.RequestAborted);
            return;
        }

        // Whatever the program wants with a second call: it was not reserved in any budget.
        if (_settings.SingleCall && Interlocked.Increment(ref _calls) > 1)
        {
            await WriteFailureAsync(context, new ProviderFailure(StatusCodes.Status502BadGateway, null, null));
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_settings.Url, context.Request.Path.Value + context.Request.QueryString.ToUriComponent()))
        {
            Content = new StreamContent(context.Request.Body),
        };
        foreach (var (name, values) in context.Request.Headers.Where(header => !NotForwarded.Contains(header.Key) && !header.Key.Equals(_settings.Header, StringComparison.OrdinalIgnoreCase)))
        {
            if (!request.Headers.TryAddWithoutValidation(name, values.AsEnumerable()))
            {
                request.Content.Headers.TryAddWithoutValidation(name, values.AsEnumerable());
            }
        }

        request.Headers.TryAddWithoutValidation(_settings.Header, _settings.Credential);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            if (_settings.SingleCall && !response.IsSuccessStatusCode)
            {
                await WriteFailureAsync(context, ProviderFailure.Create((int)response.StatusCode, SecondsToWait(response), await ReadStartAsync(response.Content, context.RequestAborted)));
                return;
            }

            if ((int)response.StatusCode is >= 300 and < 400)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                return;
            }

            context.Response.StatusCode = (int)response.StatusCode;
            foreach (var (name, values) in response.Headers.Concat(response.Content.Headers).Where(static header => !NotReturned.Contains(header.Key)))
            {
                context.Response.Headers[name] = values.ToArray();
            }

            // Answers are streamed by the provider: every part goes on at once.
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
        catch (HttpRequestException) when (!context.Response.HasStarted)
        {
            if (_settings.SingleCall)
            {
                await WriteFailureAsync(context, new ProviderFailure(StatusCodes.Status502BadGateway, null, null));
                return;
            }

            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
    }

    public void Dispose() => _http.Dispose();

    private static Task WriteFailureAsync(HttpContext context, ProviderFailure failure)
    {
        context.Response.StatusCode = ProviderFailure.WrappedStatus;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(failure.Wrap(), context.RequestAborted);
    }

    private static long? SecondsToWait(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => (long)delta.TotalSeconds,
        { Date: { } date } => (long)(date - DateTimeOffset.UtcNow).TotalSeconds,
        _ => null,
    };

    private static async Task<byte[]> ReadStartAsync(HttpContent content, CancellationToken ct)
    {
        await using var source = await content.ReadAsStreamAsync(ct);
        var buffer = new byte[MaxFailureBytes];
        return buffer[..await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct)];
    }

    /// <summary>Clients send their key in different headers.</summary>
    private bool HasToken(IHeaderDictionary headers)
    {
        var bearer = headers.Authorization.ToString();
        var value = bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? bearer["Bearer ".Length..] : headers["X-Api-Key"].ToString();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(value), _token);
    }
}

/// <param name="Url">Address of the provider.</param>
/// <param name="Paths">Paths that can be called.</param>
/// <param name="Header">Header with the credential.</param>
/// <param name="Credential">Its complete value.</param>
/// <param name="Private">A private address is allowed.</param>
/// <param name="Token">The key of this job.</param>
/// <param name="Seconds">How long the gateway lives.</param>
/// <param name="Canned">Set for a rehearsal: this is said, and nobody is asked.</param>
/// <param name="SingleCall">See <see cref="ProviderAccess.SingleCall"/>.</param>
internal sealed record GatewaySettings(Uri Url, string[] Paths, string Header, string Credential, bool Private, string Token, int Seconds, CannedAnswer? Canned = null, bool SingleCall = false);
