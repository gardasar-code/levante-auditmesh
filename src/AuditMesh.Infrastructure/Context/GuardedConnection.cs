using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Infrastructure.Context;

/// <summary>
/// HTTP to one address and nowhere else. The address is checked after the name is resolved and used as it was checked. Redirects,
/// proxies and cookies are off. A refusal stops the whole conversation: the library above would repeat the request or wait.
/// </summary>
internal sealed class GuardedConnection : DelegatingHandler
{
    private const int MaxResponseBytes = 1024 * 1024;

    private readonly Uri _endpoint;
    private readonly AuthenticationHeaderValue? _credential;
    private readonly CancellationTokenSource _stopped = new();

    public GuardedConnection(Uri endpoint, bool privateHost, string? token)
    {
        _endpoint = endpoint;
        _credential = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        InnerHandler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            MaxResponseHeadersLength = 32,
            ConnectCallback = (context, ct) => ConnectAsync(context.DnsEndPoint, privateHost, ct),
        };
    }

    /// <summary>Set once, by the first problem.</summary>
    public ContextAnswer? Refusal { get; private set; }

    /// <summary>Cancelled by a refusal.</summary>
    public CancellationToken Stopped => _stopped.Token;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri != _endpoint)
        {
            throw Refuse(ContextStatus.Denied, "The server asked for another address.");
        }

        request.Headers.Authorization = _credential;
        var response = await base.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw Refuse(ContextStatus.Denied, "The server answered with a redirect.");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            response.Dispose();
            throw Refuse(ContextStatus.Unavailable, "The server did not accept the credential.");
        }

        var limited = new StreamContent(new LimitedStream(await response.Content.ReadAsStreamAsync(cancellationToken), this));
        foreach (var (name, values) in response.Content.Headers)
        {
            limited.Headers.TryAddWithoutValidation(name, values);
        }

        response.Content = limited;
        return response;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stopped.Dispose();
        }

        base.Dispose(disposing);
    }

    private async ValueTask<Stream> ConnectAsync(DnsEndPoint target, bool privateHost, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(target.Host, ct);
        if (addresses.Length == 0 || !Array.TrueForAll(addresses, address => AddressRules.IsAllowed(address, privateHost)))
        {
            throw Refuse(ContextStatus.Denied, "The name of the server leads to an address that is not allowed.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, target.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private HttpRequestException Refuse(ContextStatus status, string reason)
    {
        Refusal ??= new ContextAnswer(status, reason);
        _stopped.Cancel();
        return new HttpRequestException(reason);
    }

    private sealed class LimitedStream(Stream inner, GuardedConnection owner) : Stream
    {
        private long _read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await inner.ReadAsync(buffer, cancellationToken));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Count(int bytes) => (_read += bytes) <= MaxResponseBytes ? bytes : throw owner.Refuse(ContextStatus.Denied, "The answer of the server is too large.");
    }
}
