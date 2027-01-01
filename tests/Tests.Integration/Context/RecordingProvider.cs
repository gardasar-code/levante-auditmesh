using System.Collections.Concurrent;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Infrastructure.Agents;

namespace Levante.AuditMesh.Tests.Integration.Context;

/// <summary>The ordinary fake with a memory. It is asked under the same name.</summary>
internal sealed class RecordingProvider : IAgentProvider
{
    private readonly FakeAgentProvider _inner = new();

    public ConcurrentQueue<AgentRequest> Requests { get; } = [];

    public string Id => _inner.Id;

    public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => _inner.ProbeAsync(ct);

    public IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, CancellationToken ct)
    {
        Requests.Enqueue(request);
        return _inner.ExecuteAsync(request, ct);
    }
}
