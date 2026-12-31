using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Execution;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>Claude Code, called as <c>claude --print --output-format stream-json</c>. How it is started is in build/agents/claude.</summary>
public sealed class ClaudeProvider(SandboxClient sandbox) : SandboxedAgent(ProviderCatalog.Claude, sandbox)
{
    private protected override AgentOutput CreateOutput(AgentRequest request) => new ClaudeOutput();
}

/// <summary>Messages of Claude Code. The last one, "result", says everything about the end; failures have a status and a name.</summary>
internal sealed partial class ClaudeOutput : AgentOutput
{
    private string? _error;

    protected override void Read(JsonElement item)
    {
        switch (item.GetProperty("type").GetString(), Text(item, "subtype"))
        {
            case ("system", "init"):
                Version = Text(item, "claude_code_version") is { } version && VersionText().IsMatch(version) ? version : null;
                break;
            case ("assistant", _):
                // The program writes its own messages about failures under this name.
                if (Text(item.GetProperty("message"), "model") is { } model && model != "<synthetic>")
                {
                    Model = model.Length <= 100 ? model : null;
                }

                _error = Text(item, "error") ?? _error;
                break;
            case ("result", var subtype):
                Usage = ReadUsage(item.GetProperty("usage"));
                if (item.GetProperty("is_error").GetBoolean() || subtype != "success")
                {
                    Failure = Classify(item, subtype);
                }
                else
                {
                    Answer = item.TryGetProperty("structured_output", out var answer) && answer.ValueKind == JsonValueKind.Object ? answer.GetRawText() : null;
                    IsComplete = true;
                }

                break;
        }
    }

    private AgentEvent.Failed Classify(JsonElement result, string? subtype)
    {
        var status = result.TryGetProperty("api_error_status", out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
        var message = Text(result, "result") ?? string.Empty;
        return (subtype, status, _error) switch
        {
            ("error_max_structured_output_retries", _, _) => new AgentEvent.Failed(AgentFailureKind.Malformed),
            _ when Text(result, "stop_reason") == "refusal" => new AgentEvent.Failed(AgentFailureKind.Refusal),
            (_, _, "billing_error") => new AgentEvent.Failed(AgentFailureKind.Quota),
            (_, 401 or 403, _) => new AgentEvent.Failed(AgentFailureKind.Authentication),
            // The spending limit of an account has the status of too many calls, but its own text.
            (_, 429, _) when message.Contains("usage limit", StringComparison.OrdinalIgnoreCase) => new AgentEvent.Failed(AgentFailureKind.Quota, ReadMoment(message)),
            (_, 429, _) => new AgentEvent.Failed(AgentFailureKind.RateLimit),
            _ => new AgentEvent.Failed(AgentFailureKind.Unavailable),
        };
    }

    /// <summary>Claude counts the parts of the input that came from its cache or went into it separately.</summary>
    private static AgentUsage ReadUsage(JsonElement usage)
    {
        var cached = Number(usage, "cache_read_input_tokens");
        return new AgentUsage(Number(usage, "input_tokens") + (Number(usage, "cache_creation_input_tokens") ?? 0) + (cached ?? 0), cached, Number(usage, "output_tokens"));
    }

    private static DateTimeOffset? ReadMoment(string message) =>
        Moment().Match(message) is { Success: true } match
        && DateTimeOffset.TryParse($"{match.Groups[1].Value} {match.Groups[2].Value}", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment)
            ? moment
            : null;

    [GeneratedRegex(@"regain access on (\d{4}-\d\d-\d\d) at (\d\d:\d\d) UTC")]
    private static partial Regex Moment();

    [GeneratedRegex(@"^\d+\.\d+\.\d+[\w.+-]{0,40}\z")]
    private static partial Regex VersionText();
}
