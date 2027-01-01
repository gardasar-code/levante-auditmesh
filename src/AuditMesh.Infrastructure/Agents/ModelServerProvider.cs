using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Execution;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>
/// A server with the Chat Completions API: a model in the own network, or a vendor that offers this API. The executor asks it from a sandbox,
/// so the credential and the limits are treated as those of every other agent.
/// </summary>
public sealed class ModelServerProvider(SandboxClient sandbox, TimeProvider time) : SandboxedAgent(ProviderCatalog.ModelServer, sandbox)
{
    private protected override AgentOutput CreateOutput(AgentRequest request) =>
        new ModelServerOutput(Encoding.UTF8.GetByteCount(request.Instructions.Text) + Encoding.UTF8.GetByteCount(request.Evidence), time);
}

/// <summary>
/// The answer of the server with its status, as the executor passes it on. Servers of many authors use this API and differ in their errors:
/// what is not known counts as "not available" and never as an answer.
/// </summary>
/// <param name="questionBytes">Size of the question.</param>
/// <param name="time">For the pause a server asks for.</param>
internal sealed class ModelServerOutput(long questionBytes, TimeProvider time) : AgentOutput
{
    /// <summary>
    /// Code and JSON need a token for every three to six bytes. A server that counted far fewer read only a part of the question, and
    /// "nothing found" would be wrong. This is the last barrier: the first one is the limit in the settings.
    /// </summary>
    public const int MostBytesPerToken = 12;

    protected override void Read(JsonElement item)
    {
        switch (item.GetProperty("type").GetString())
        {
            case "started":
                Version = Text(item, "version");
                break;
            case "response":
                ReadResponse(item.GetProperty("status").GetInt32(), Number(item, "retryAfter"), item.GetProperty("body"));
                break;
        }
    }

    private void ReadResponse(int status, long? retryAfter, JsonElement body)
    {
        if (status != 200)
        {
            Failure = ChatFailure.Classify(status, retryAfter, body, time);
            return;
        }

        if (Text(body, "model") is { Length: > 0 and <= 100 } model && !model.Any(char.IsControl))
        {
            Model = model;
        }

        if (body.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            Usage = new AgentUsage(
                Number(usage, "prompt_tokens"),
                usage.TryGetProperty("prompt_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object ? Number(details, "cached_tokens") : null,
                Number(usage, "completion_tokens"));
        }

        var choice = body.GetProperty("choices").EnumerateArray().First();
        var message = choice.GetProperty("message");
        var reason = Text(choice, "finish_reason");
        if (Usage?.InputTokens is { } read && read * MostBytesPerToken < questionBytes)
        {
            Failure = new AgentEvent.Failed(AgentFailureKind.TooLong);
        }
        else if (reason == "content_filter" || Text(message, "refusal") is { Length: > 0 })
        {
            Failure = new AgentEvent.Failed(AgentFailureKind.Refusal);
        }
        else if (reason != "stop")
        {
            // Usually the answer reached a limit and was cut.
            Failure = new AgentEvent.Failed(AgentFailureKind.Malformed);
        }
        else
        {
            Answer = Text(message, "content");
            IsComplete = true;
        }
    }
}
