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
            context.Response.StatusCode = canned.Status;
            context.Response.ContentType = canned.ContentType;
            await context.Response.WriteAsync(canned.Body, context.RequestAborted);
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
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
    }

    public void Dispose() => _http.Dispose();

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
internal sealed record GatewaySettings(Uri Url, string[] Paths, string Header, string Credential, bool Private, string Token, int Seconds, CannedAnswer? Canned = null);
