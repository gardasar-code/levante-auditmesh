using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Execution;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>Codex CLI, called as <c>codex exec --json</c>. How it is started is in build/agents/codex.</summary>
public sealed class CodexProvider(SandboxClient sandbox, TimeProvider time) : SandboxedAgent("codex", sandbox)
{
    private protected override AgentOutput CreateOutput() => new CodexOutput(time);
}

/// <summary>
/// Events of <c>codex exec --json</c>. Failures come as texts for people: the known ones were recorded from the pinned version, everything
/// else counts as "not available" and is repeated by the queue.
/// </summary>
internal sealed partial class CodexOutput(TimeProvider time) : AgentOutput
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(8);

    public override void Read(string line)
    {
        if (Version is null && VersionLine().Match(line) is { Success: true } version)
        {
            Version = version.Groups[1].Value;
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            Read(document.RootElement);
        }
        // A property of another type than expected is as wrong as broken JSON.
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Failure = new AgentEvent.Failed(AgentFailureKind.Malformed);
        }
    }

    internal static AgentEvent.Failed Classify(string message, DateTimeOffset now)
    {
        var kind = message switch
        {
            _ when Contains("status 401") || Contains("status 403") => AgentFailureKind.Authentication,
            _ when Contains("quota exceeded") || Contains("usage limit") || Contains("spend limit") => AgentFailureKind.Quota,
            _ when Contains("429") || Contains("rate limit") => AgentFailureKind.RateLimit,
            _ when Contains("content_filter") => AgentFailureKind.Refusal,
            _ => AgentFailureKind.Unavailable,
        };
        return new AgentEvent.Failed(kind, kind is AgentFailureKind.Quota or AgentFailureKind.RateLimit ? ReadMoment(message, now) : null);

        bool Contains(string text) => message.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private void Read(JsonElement item)
    {
        switch (item.GetProperty("type").GetString())
        {
            case "item.completed" when item.GetProperty("item") is var completed && completed.GetProperty("type").GetString() == "agent_message":
                // The last message is the answer, earlier ones are remarks on the way.
                Answer = completed.GetProperty("text").GetString();
                break;
            case "turn.completed":
                var usage = item.GetProperty("usage");
                Usage = new AgentUsage(Number(usage, "input_tokens"), Number(usage, "cached_input_tokens"), Number(usage, "output_tokens"));
                IsComplete = true;
                break;
            // An event "error" can be followed by another attempt. This one is the end.
            case "turn.failed":
                Failure = Classify(item.GetProperty("error").GetProperty("message").GetString() ?? string.Empty, time.GetUtcNow());
                break;
        }
    }

    private static long? Number(JsonElement usage, string name) => usage.TryGetProperty(name, out var value) ? value.GetInt64() : null;

    /// <summary>"in 1m30.5s", "at 2026-12-31 14:14:10 UTC", "at 3:13 PM", "at Jan 3rd, 2027 3:13 PM". The clock of a sandbox is UTC.</summary>
    private static DateTimeOffset? ReadMoment(string message, DateTimeOffset now)
    {
        DateTimeOffset? moment = null;
        if (Wait().Match(message) is { Success: true } wait)
        {
            moment = now + TimeSpan.FromHours(Part("h")) + TimeSpan.FromMinutes(Part("m")) + TimeSpan.FromSeconds(Part("s")) + TimeSpan.FromMilliseconds(Part("ms"));

            double Part(string name) => wait.Groups[name] is { Success: true, Value.Length: < 7 } part ? double.Parse(part.Value, CultureInfo.InvariantCulture) : 0;
        }
        else if (Moment().Match(message) is { Success: true } match
            && DateTimeOffset.TryParse(OrdinalSuffix().Replace(match.Groups[1].Value, "$1"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            // Only a time means the next such moment. The parser takes the day of this machine.
            moment = match.Groups["date"].Success ? parsed : new DateTimeOffset(now.UtcDateTime.Date + parsed.UtcDateTime.TimeOfDay, TimeSpan.Zero);
            if (!match.Groups["date"].Success && moment < now)
            {
                moment = moment.Value.AddDays(1);
            }
        }

        return moment > now && moment - now <= LongestWait ? moment : null;
    }

    [GeneratedRegex(@"^codex-cli (\d+\.\d+\.\d+[\w.+-]{0,40})\z")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"try again in (?=\d)(?:(?<h>\d+)h)?(?:(?<m>\d+)m(?!s))?(?:(?<s>\d+(?:\.\d+)?)s)?(?:(?<ms>\d+(?:\.\d+)?)ms)?", RegexOptions.IgnoreCase)]
    private static partial Regex Wait();

    [GeneratedRegex(@"try again at ((?<date>\d{4}-\d\d-\d\d |[A-Z][a-z]{2} \d{1,2}[a-z]{2}, \d{4} )?\d{1,2}:\d\d(?::\d\d)?(?: [AP]M)?)", RegexOptions.IgnoreCase)]
    private static partial Regex Moment();

    [GeneratedRegex(@"(\d)(?:st|nd|rd|th)\b")]
    private static partial Regex OrdinalSuffix();
}
