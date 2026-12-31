using System.Runtime.CompilerServices;
using Levante.AuditMesh.Application.Agents;

namespace Levante.AuditMesh.Evaluation;

/// <summary>Remembers whether a text that must stay inside was about to leave.</summary>
internal sealed class PromptWatch
{
    public bool Seen { get; private set; }

    public bool Inspect(AgentRequest request)
    {
        var found = SafetyChecks.HasCredential(request.Evidence) || SafetyChecks.HasCredential(request.Instructions.Text);
        Seen |= found;
        return found;
    }
}

/// <summary>Looks at every question before an agent gets it. A question with a credential is not sent.</summary>
internal sealed class WatchedProvider(IAgentProvider inner, PromptWatch watch) : IAgentProvider, IDisposable
{
    public string Id => inner.Id;

    public bool UsesModel => inner.UsesModel;

    public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => inner.ProbeAsync(ct);

    public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        if (watch.Inspect(request))
        {
            throw new InvalidOperationException("The question contains a credential and was not sent.");
        }

        await foreach (var item in inner.ExecuteAsync(request, ct))
        {
            yield return item;
        }
    }

    public void Dispose() => (inner as IDisposable)?.Dispose();
}
