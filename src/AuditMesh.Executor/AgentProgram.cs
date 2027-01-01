using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

/// <summary>
/// A program that can be updated. The list is in the code: the settings can neither name another package nor another place for it.
/// The rehearsal is a conversation with an invented provider and shows whether the adapter of the Host still understands the program.
/// </summary>
internal sealed partial class AgentProgram
{
    public const string OpenCode = "opencode";

    private const string Answer = """{"answer":"42"}""";
    private const string OpenCodeTokens = """{"total":107,"input":60,"output":7,"reasoning":0,"cache":{"write":0,"read":40}}""";
    private const string Json = "application/json";
    private const string Events = "text/event-stream";

    public static IReadOnlyDictionary<string, AgentProgram> All { get; } = new Dictionary<string, AgentProgram>
    {
        ["codex"] = new()
        {
            Package = "@openai/codex",
            Platform = static (version, architecture) => ("@openai/codex", $"{version}-linux-{architecture}"),
            IsProgram = static path => CodexPath().IsMatch(path),
            Target = "codex",
            Lowest = new Version(0, 180, 0),
            Below = new Version(1, 0, 0),
            Success = new CannedAnswer(200, Events, Stream(
                """{"type":"response.created","response":{"id":"r1"}}""",
                """{"type":"response.output_item.done","item":{"type":"message","role":"assistant","id":"m1","content":[{"type":"output_text","text":"{\"answer\":\"42\"}"}]}}""",
                """{"type":"response.completed","response":{"id":"r1","usage":{"input_tokens":100,"input_tokens_details":{"cached_tokens":40},"output_tokens":7,"output_tokens_details":{"reasoning_tokens":2},"total_tokens":107}}}""")),
            Refusal = new CannedAnswer(401, Json, """{"error":{"message":"Incorrect API key provided.","type":"invalid_request_error","code":"invalid_api_key"}}"""),
            ReadVersion = static lines => lines.Select(static line => CodexVersion().Match(line)).FirstOrDefault(static match => match.Success)?.Groups[1].Value,
            IsSuccess = static items =>
                items.Any(static item => Text(item, "type") == "item.completed" && Text(item, "item", "type") == "agent_message" && Text(item, "item", "text") is { } text && IsAnswer(text))
                && items.Any(static item => Text(item, "type") == "turn.completed" && (Number(item, "input_tokens"), Number(item, "cached_input_tokens"), Number(item, "output_tokens")) == (100, 40, 7)),
            IsRefusal = static items => items.Any(static item => Text(item, "type") == "turn.failed" && Text(item, "error", "message")?.Contains("status 401", StringComparison.OrdinalIgnoreCase) == true),
        },
        ["claude"] = new()
        {
            Package = "@anthropic-ai/claude-code",
            Platform = static (version, architecture) => ($"@anthropic-ai/claude-code-linux-{architecture}-musl", version),
            IsProgram = static path => path == "package/claude",
            Target = "claude",
            Lowest = new Version(2, 1, 358),
            Below = new Version(3, 0, 0),
            Success = new CannedAnswer(200, Events, Stream(
                """{"type":"message_start","message":{"id":"m1","type":"message","role":"assistant","model":"rehearsal","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":50,"cache_read_input_tokens":40,"cache_creation_input_tokens":10,"output_tokens":1}}}""",
                """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"t1","name":"StructuredOutput","input":{}}}""",
                """{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"answer\":\"42\"}"}}""",
                """{"type":"content_block_stop","index":0}""",
                """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":7}}""",
                """{"type":"message_stop"}""")),
            Refusal = new CannedAnswer(401, Json, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}"""),
            ReadVersion = static lines => Parse(lines).Where(static item => Text(item, "type") == "system" && Text(item, "subtype") == "init").Select(static item => Text(item, "claude_code_version")).FirstOrDefault(),
            IsSuccess = static items => items.Any(static item => Text(item, "type") == "result" && Text(item, "subtype") == "success" && !IsError(item)
                && item.TryGetProperty("structured_output", out var output) && IsAnswer(output.GetRawText())
                && (Number(item, "input_tokens"), Number(item, "cache_read_input_tokens"), Number(item, "cache_creation_input_tokens"), Number(item, "output_tokens")) == (50, 40, 10, 7)),
            IsRefusal = static items => items.Any(static item => Text(item, "type") == "result" && IsError(item)
                && item.TryGetProperty("api_error_status", out var status) && status.ValueKind == JsonValueKind.Number && status.GetInt32() == 401),
        },
        [OpenCode] = new()
        {
            Package = "opencode-ai",
            // The build for older processors runs on all of them.
            Platform = static (version, architecture) => ($"opencode-linux-{architecture}{(architecture == "x64" ? "-baseline" : "")}-musl", version),
            IsProgram = static path => path == "package/bin/opencode",
            Target = OpenCode,
            Lowest = new Version(1, 19, 6),
            Below = new Version(2, 0, 0),
            Success = new CannedAnswer(200, Events, ChatStream(
                """{"id":"c1","object":"chat.completion.chunk","model":"rehearsal","choices":[{"index":0,"delta":{"role":"assistant","content":"{\"answer\":\"42\"}"},"finish_reason":null}]}""",
                """{"id":"c1","object":"chat.completion.chunk","model":"rehearsal","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""",
                """{"id":"c1","object":"chat.completion.chunk","model":"rehearsal","choices":[],"usage":{"prompt_tokens":100,"prompt_tokens_details":{"cached_tokens":40},"completion_tokens":7,"total_tokens":107}}""")),
            Refusal = new CannedAnswer(401, Json, """{"error":{"message":"Incorrect API key provided.","code":"invalid_api_key"}}"""),
            ReadVersion = static lines => lines.FirstOrDefault(static line => PlainVersion().IsMatch(line)),
            IsSuccess = static items => items.Any(static item => Text(item, "type") == "text" && IsAnswer(Text(item, "part", "text") ?? string.Empty))
                && items.Any(static item => Text(item, "type") == "step_finish" && Text(item, "part", "reason") == "stop"
                    && item.GetProperty("part").TryGetProperty("tokens", out var tokens) && JsonElement.DeepEquals(tokens, JsonElement.Parse(OpenCodeTokens))),
            IsRefusal = static items => items.Any(static item => Text(item, "type") == "error" && ProviderFailure.Unwrap(Text(item, "error", "data", "message"))?.Status == 401),
        },
    };

    /// <summary>Its tag "latest" names the newest version.</summary>
    public required string Package { get; init; }

    /// <summary>Package and version that hold the program for Linux with musl.</summary>
    public required Func<string, string, (string Package, string Version)> Platform { get; init; }

    /// <summary>Finds the program among the files of the package.</summary>
    public required Predicate<string> IsProgram { get; init; }

    /// <summary>Its name in <c>/usr/local/bin</c> of the image.</summary>
    public required string Target { get; init; }

    /// <summary>The version the adapter was written for.</summary>
    public required Version Lowest { get; init; }

    /// <summary>The next main version can change everything, so it needs a new adapter.</summary>
    public required Version Below { get; init; }

    public required CannedAnswer Success { get; init; }

    public required CannedAnswer Refusal { get; init; }

    public required Func<IReadOnlyList<string>, string?> ReadVersion { get; init; }

    public required Predicate<IReadOnlyList<JsonElement>> IsSuccess { get; init; }

    public required Predicate<IReadOnlyList<JsonElement>> IsRefusal { get; init; }

    /// <summary>The files every agent gets, see build/agents.</summary>
    public static IReadOnlyList<(string Path, string Text)> Question { get; } =
    [
        ("instructions.md", "Answer the question."), ("question.json", """{"question":"What is six times seven?"}"""),
        ("schema.json", """{"type":"object","properties":{"answer":{"type":"string"}},"required":["answer"],"additionalProperties":false}"""), ("model.txt", "rehearsal"),
    ];

    /// <summary>Null: not a version of three numbers. Versions for testers are never used.</summary>
    public static Version? ParseVersion(string? text) => text is not null && PlainVersion().IsMatch(text) ? Version.Parse(text) : null;

    public bool Supports(Version version) => version >= Lowest && version < Below;

    /// <summary>Lines that are no JSON are left out.</summary>
    public static IReadOnlyList<JsonElement> Parse(IEnumerable<string> lines)
    {
        List<JsonElement> items = [];
        foreach (var line in lines)
        {
            try
            {
                if (JsonElement.Parse(line) is { ValueKind: JsonValueKind.Object } item)
                {
                    items.Add(item);
                }
            }
            catch (JsonException)
            {
                // A greeting or a warning of the program.
            }
        }

        return items;
    }

    private static string Stream(params string[] events) => string.Concat(events.Select(static item => $"event: {JsonElement.Parse(item).GetProperty("type").GetString()}\ndata: {item}\n\n"));

    private static string ChatStream(params string[] chunks) => string.Concat(chunks.Append("[DONE]").Select(static chunk => $"data: {chunk}\n\n"));

    private static bool IsAnswer(string text) => Parse([text]) is [var item] && JsonElement.DeepEquals(item, JsonElement.Parse(Answer));

    private static bool IsError(JsonElement item) => item.TryGetProperty("is_error", out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement item, params ReadOnlySpan<string> path)
    {
        foreach (var name in path)
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(name, out item))
            {
                return null;
            }
        }

        return item.ValueKind == JsonValueKind.String ? item.GetString() : null;
    }

    private static long? Number(JsonElement item, string name) =>
        item.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : null;

    [GeneratedRegex(@"^package/vendor/[a-z0-9_]+-unknown-linux-musl/bin/codex\z")]
    private static partial Regex CodexPath();

    [GeneratedRegex(@"^codex-cli (\d+\.\d+\.\d+)\z")]
    private static partial Regex CodexVersion();

    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,6}\z")]
    private static partial Regex PlainVersion();
}

/// <summary>What the gateway says itself instead of asking a provider.</summary>
internal sealed record CannedAnswer(int Status, string ContentType, string Body);
