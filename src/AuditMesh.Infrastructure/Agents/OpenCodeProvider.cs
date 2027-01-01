using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>OpenCode, called as <c>opencode run --format json</c> in front of a server with the Chat Completions API. How it is started is in build/agents/opencode.</summary>
public sealed class OpenCodeProvider(SandboxClient sandbox, TimeProvider time) : SandboxedAgent(ProviderCatalog.OpenCode, sandbox)
{
    private protected override AgentOutput CreateOutput(AgentRequest request) =>
        new OpenCodeOutput(Encoding.UTF8.GetByteCount(request.Instructions.Text) + Encoding.UTF8.GetByteCount(request.Evidence), time);
}

/// <summary>Events of OpenCode. Failures of the server come in the envelope of the gateway, see <see cref="ProviderFailure"/>.</summary>
/// <param name="questionBytes">Size of the question.</param>
/// <param name="time">For the pause a server asks for.</param>
internal sealed partial class OpenCodeOutput(long questionBytes, TimeProvider time) : AgentOutput
{
    private readonly StringBuilder _text = new();

    public override void Read(string line)
    {
        if (Version is null && VersionLine().IsMatch(line))
        {
            Version = line;
            return;
        }

        base.Read(line);
    }

    protected override void Read(JsonElement item)
    {
        switch (item.GetProperty("type").GetString())
        {
            case "text":
                _text.Append(item.GetProperty("part").GetProperty("text").GetString());
                break;
            case "step_finish":
                ReadEnd(item.GetProperty("part"));
                break;
            case "error":
                // The same failure can come twice: with the end of the step and as an error.
                Failure ??= ReadFailure(item.GetProperty("error"));
                break;
        }
    }

    private void ReadEnd(JsonElement part)
    {
        if (part.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object)
        {
            Usage = ReadUsage(tokens);
        }

        if (Usage?.InputTokens is { } read && read * ModelServerOutput.MostBytesPerToken < questionBytes)
        {
            Failure = new AgentEvent.Failed(AgentFailureKind.TooLong);
            return;
        }

        switch (Text(part, "reason"))
        {
            case "stop":
                Answer = _text.Length == 0 ? null : WithoutFence(_text.ToString());
                IsComplete = true;
                break;
            case "content-filter":
                Failure = new AgentEvent.Failed(AgentFailureKind.Refusal);
                break;
            default:
                // Usually the answer reached a limit and was cut.
                Failure = new AgentEvent.Failed(AgentFailureKind.Malformed);
                break;
        }
    }

    private AgentEvent.Failed ReadFailure(JsonElement error)
    {
        var message = error.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? Text(data, "message") : null;
        return ProviderFailure.Unwrap(message) is { } failure
            ? ChatFailure.Classify(failure.Status, failure.RetryAfter, failure.Body ?? default, time)
            : new AgentEvent.Failed(Text(error, "name") switch
            {
                "ContentFilterError" => AgentFailureKind.Refusal,
                "ContextOverflowError" => AgentFailureKind.TooLong,
                "MessageOutputLengthError" => AgentFailureKind.Malformed,
                _ => AgentFailureKind.Unavailable,
            });
    }

    /// <summary>The program counts thinking and the parts of the input from a cache separately. Without a report of the server it writes zeros.</summary>
    private static AgentUsage? ReadUsage(JsonElement tokens)
    {
        var (input, output) = (Number(tokens, "input") ?? 0, (Number(tokens, "output") ?? 0) + (Number(tokens, "reasoning") ?? 0));
        var (cached, written) = tokens.TryGetProperty("cache", out var cache) && cache.ValueKind == JsonValueKind.Object ? (Number(cache, "read") ?? 0, Number(cache, "write") ?? 0) : (0, 0);
        return input + cached + written + output == 0 ? null : new AgentUsage(input + cached + written, cached, output);
    }

    /// <summary>Models without a strict schema like to put JSON into a block of Markdown. Everything else around the answer makes it wrong.</summary>
    private static string WithoutFence(string text) => Fence().Match(text) is { Success: true } match ? match.Groups[1].Value : text;

    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,6}\z")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"\A\s*```(?:json)?[ \t]*\r?\n(\{.*\})\s*```\s*\z", RegexOptions.Singleline)]
    private static partial Regex Fence();
}
