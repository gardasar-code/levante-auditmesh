using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Levante.AuditMesh.Tests.Aspire;

/// <summary>
/// Accepts traces over OTLP/HTTP and keeps the raw protobuf messages. In protobuf a trace id is 16 raw bytes and a name is plain
/// UTF-8, so a test can look for them without the schema.
/// </summary>
internal sealed class TraceReceiver : IAsyncDisposable
{
    private readonly ConcurrentQueue<byte[]> _messages = new();
    private readonly WebApplication _app;

    private TraceReceiver(WebApplication app) => _app = app;

    public string Address => _app.Urls.Single();

    public static async Task<TraceReceiver> StartAsync(CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var receiver = new TraceReceiver(builder.Build());
        receiver._app.MapPost("/v1/{signal}", receiver.ReceiveAsync);
        await receiver._app.StartAsync(ct);
        return receiver;
    }

    public async Task WaitForAsync(CancellationToken ct, params ReadOnlyMemory<byte>[] parts)
    {
        while (!_messages.Any(message => parts.All(part => message.AsSpan().IndexOf(part.Span) >= 0)))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
        }
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task ReceiveAsync(HttpRequest request, string signal)
    {
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
        if (signal == "traces")
        {
            _messages.Enqueue(body.ToArray());
        }
    }
}
