using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Levante.AuditMesh.Executor;

/// <summary>The few calls of the Docker Engine API the executor needs. Only the local socket: a remote engine would need its own protection.</summary>
internal sealed class DockerEngine : IDisposable
{
    /// <summary>Docker 28: the first engine with isolated gateways of networks.</summary>
    public const string ApiVersion = "1.48";

    /// <summary>For hundreds of megabytes.</summary>
    public static readonly TimeSpan LongCall = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;

    public DockerEngine(ExecutorOptions options) => _http = new HttpClient(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectCallback = async (_, ct) =>
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(options.DockerSocket), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    })
    { BaseAddress = new Uri($"http://docker/v{ApiVersion}/"), Timeout = Timeout.InfiniteTimeSpan };

    public Task<JsonElement> GetAsync(string path, CancellationToken ct) => CallAsync(HttpMethod.Get, path, null, ct);

    public Task<JsonElement> PostAsync(string path, object? body, CancellationToken ct, TimeSpan? timeout = null) =>
        CallAsync(HttpMethod.Post, path, body is null ? null : new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body)) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } }, ct, timeout);

    /// <summary>What is already gone counts as removed.</summary>
    public async Task DeleteAsync(string path, CancellationToken ct)
    {
        try
        {
            await CallAsync(HttpMethod.Delete, path, null, ct);
        }
        catch (DockerException exception) when (exception.Status == HttpStatusCode.NotFound)
        {
        }
    }

    public Task UploadAsync(string container, string directory, Stream archive, CancellationToken ct) =>
        CallAsync(HttpMethod.Put, $"containers/{container}/archive?path={Uri.EscapeDataString(directory)}",
            new StreamContent(archive) { Headers = { ContentType = new MediaTypeHeaderValue("application/x-tar") } }, ct, LongCall);

    /// <summary>Waits until the container stops and returns its exit code.</summary>
    public async Task<int> WaitAsync(string container, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, $"containers/{container}/wait", null, ct);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return document.RootElement.GetProperty("StatusCode").GetInt32();
    }

    /// <summary>Has to be opened before the container starts: the engine keeps no log of it.</summary>
    public async Task<ContainerOutput> AttachAsync(string container, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Post, $"containers/{container}/attach?stream=1&stdout=1&stderr=1", null, ct);
        return new ContainerOutput(response, await response.Content.ReadAsStreamAsync(ct));
    }

    public void Dispose() => _http.Dispose();

    private async Task<JsonElement> CallAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(timeout ?? CallTimeout);
        try
        {
            using var response = await SendAsync(method, path, content, limited.Token);
            var body = await response.Content.ReadAsByteArrayAsync(limited.Token);
            return body.Length == 0 ? default : JsonElement.Parse(body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DockerException(null, "The container engine did not answer in time.");
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException exception)
        {
            throw new DockerException(null, "The container engine is not available.", exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw new DockerException(response.StatusCode, $"The container engine refused {method} {path.Split('?')[0]}: {await response.Content.ReadAsStringAsync(ct)}");
        }
    }
}

internal sealed class DockerException(HttpStatusCode? status, string message, Exception? inner = null) : Exception(message, inner)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Standard output and error of a container, mixed in frames of 8 bytes of header and the text.</summary>
internal sealed class ContainerOutput(IDisposable owner, Stream stream) : IDisposable
{
    /// <summary>Lines in the order they came. The end of the stream also ends an unfinished line.</summary>
    /// <exception cref="OutputLimitException">There is more than the limit.</exception>
    public async IAsyncEnumerable<(bool IsError, string Line)> ReadLinesAsync(long maxBytes, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var header = new byte[8];
        var buffer = new byte[32 * 1024];
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        while (await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct) == header.Length)
        {
            var isError = header[0] == 2;
            var line = isError ? error : output;
            var left = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
            maxBytes -= left;
            if (maxBytes < 0)
            {
                throw new OutputLimitException();
            }

            while (left > 0)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), ct);
                if (count == 0)
                {
                    break;
                }

                left -= (uint)count;
                var start = 0;
                while (Array.IndexOf(buffer, (byte)'\n', start, count - start) is >= 0 and var end)
                {
                    line.Write(buffer, start, end - start);
                    yield return (isError, Take(line));
                    start = end + 1;
                }

                line.Write(buffer, start, count - start);
            }
        }

        if (output.Length > 0)
        {
            yield return (false, Take(output));
        }

        if (error.Length > 0)
        {
            yield return (true, Take(error));
        }
    }

    public void Dispose()
    {
        stream.Dispose();
        owner.Dispose();
    }

    private static string Take(MemoryStream line)
    {
        var text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length);
        line.SetLength(0);
        return text;
    }
}

internal sealed class OutputLimitException : Exception;
