using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>Errors of servers with the Chat Completions API. What is not known counts as "not available".</summary>
internal static class ChatFailure
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(8);

    public static AgentEvent.Failed Classify(int status, long? retryAfter, JsonElement body, TimeProvider time)
    {
        var error = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var inner) ? inner : body;
        var (code, type, parameter, message) = (Word("code"), Word("type"), Word("param"), error.ValueKind == JsonValueKind.String ? error.GetString()! : Word("message"));
        var retryAt = retryAfter is > 0 && retryAfter < LongestWait.TotalSeconds ? time.GetUtcNow().AddSeconds(retryAfter.Value) : (DateTimeOffset?)null;
        return status switch
        {
            401 or 403 => new AgentEvent.Failed(AgentFailureKind.Authentication),
            402 => new AgentEvent.Failed(AgentFailureKind.Quota, retryAt),
            429 when "insufficient_quota" == code || "insufficient_quota" == type => new AgentEvent.Failed(AgentFailureKind.Quota, retryAt),
            429 => new AgentEvent.Failed(AgentFailureKind.RateLimit, retryAt),
            413 => new AgentEvent.Failed(AgentFailureKind.TooLong),
            400 or 422 when code == "context_length_exceeded" || parameter == "input_tokens" || Says("context length") || Says("context size") || Says("context window") =>
                new AgentEvent.Failed(AgentFailureKind.TooLong),
            400 when code == "content_filter" => new AgentEvent.Failed(AgentFailureKind.Refusal),
            400 or 404 or 405 or 422 => new AgentEvent.Failed(AgentFailureKind.Unsupported),
            _ => new AgentEvent.Failed(AgentFailureKind.Unavailable),
        };

        // Some servers write numbers where others have names.
        string Word(string name) => error.ValueKind == JsonValueKind.Object && error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
        bool Says(string text) => message.Contains(text, StringComparison.OrdinalIgnoreCase);
    }
}
