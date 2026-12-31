using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>
/// For clients that can only start a server as a process (ADR-028). It passes messages between the standard streams and /mcp and
/// understands none of them, so the rights, the limits and the revisions are those of the server.
/// </summary>
internal static partial class StdioBridge
{
    public const string TokenVariable = "AUDITMESH_TOKEN";
    public const string TokenFileVariable = "AUDITMESH_TOKEN_FILE";

    private static readonly string[] OwnMachine = ["host.docker.internal"];

    public static async Task<int> RunAsync(string[] args)
    {
        // The output belongs to the protocol.
        using var logger = LoggerFactory.Create(static logging => logging.AddConsole(static console => console.LogToStandardErrorThreshold = LogLevel.Trace).SetMinimumLevel(LogLevel.Warning));
        var token = Environment.GetEnvironmentVariable(TokenFileVariable) is { Length: > 0 } file && File.Exists(file)
            ? (await File.ReadAllTextAsync(file)).Trim()
            : Environment.GetEnvironmentVariable(TokenVariable);
        if (args is not [var address] || ReadAddress(address) is not { } endpoint)
        {
            return await FailAsync("Use: mcp-bridge https://<host>/mcp. An address without TLS is allowed only on this machine.");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return await FailAsync($"The access token is expected in {TokenVariable} or in the file {TokenFileVariable}.");
        }

        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        await using var server = new StdioServerTransport("auditmesh", logger);
        await PumpAsync(server, endpoint, token, http, logger, CancellationToken.None);
        return 0;

        static async Task<int> FailAsync(string message)
        {
            await Console.Error.WriteLineAsync(message);
            return 2;
        }
    }

    internal static Uri? ReadAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && (uri.IsLoopback || OwnMachine.Contains(uri.Host))))
            ? uri
            : null;

    /// <summary>Ends when the client closes its stream.</summary>
    internal static async Task PumpAsync(ITransport client, Uri endpoint, string token, HttpClient http, ILoggerFactory logging, CancellationToken ct)
    {
        await using var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = endpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
                EnableStandaloneGetStream = false,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
            },
            http,
            logging);
        await using var server = await transport.ConnectAsync(ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var logger = logging.CreateLogger(typeof(StdioBridge));
        var answers = ForwardAsync(server, client, stop.Token);
        List<Task> sent = [];
        await foreach (var message in client.MessageReader.ReadAllAsync(ct))
        {
            // Requests are independent: a slow one must not hold the others.
            sent.RemoveAll(static item => item.IsCompleted);
            sent.Add(SendAsync(message));
            if (message is not JsonRpcRequest { Method: not RequestMethods.Initialize })
            {
                await sent[^1];
            }
        }

        await Task.WhenAll(sent);
        await stop.CancelAsync();
        await answers;

        async Task SendAsync(JsonRpcMessage message)
        {
            try
            {
                await server.SendMessageAsync(message, stop.Token);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException)
            {
                LogFailed(logger, (exception as HttpRequestException)?.StatusCode?.ToString() ?? exception.GetType().Name);
                if (message is JsonRpcRequest request)
                {
                    await client.SendMessageAsync(
                        new JsonRpcError
                        {
                            Id = request.Id,
                            Error = new JsonRpcErrorDetail { Code = (int)ModelContextProtocol.McpErrorCode.InternalError, Message = "The AuditMesh server refused the request or cannot be reached. An audit that was started goes on." },
                        },
                        stop.Token);
                }
            }
        }
    }

    private static async Task ForwardAsync(ITransport from, ITransport to, CancellationToken ct)
    {
        try
        {
            await foreach (var message in from.MessageReader.ReadAllAsync(ct))
            {
                await to.SendMessageAsync(message, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server did not take a message: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);
}
