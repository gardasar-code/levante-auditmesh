using System.Globalization;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Levante.AuditMesh.Executor;

/// <summary>
/// Runs inside a sandbox instead of the program of a vendor: asks a server with the Chat Completions API one question and prints what it said.
/// It decides nothing about the answer. That is the task of the adapter in the Host.
/// </summary>
internal static class ModelQuestion
{
    public const string Command = "ask";
    public const string KeyVariable = "PROVIDER_KEY";

    /// <summary>The longest answer, with the thinking.</summary>
    public const string TokensVariable = "ANSWER_TOKENS";

    /// <summary>Servers of different authors name the limit differently, and some refuse the other name.</summary>
    public const string FieldVariable = "ANSWER_TOKENS_FIELD";
    public const int MostTokens = 1_000_000;
    private const int DefaultTokens = 16_000;

    private const int MaxAnswerBytes = 8 * 1024 * 1024;

    public static IReadOnlyList<string> Fields { get; } = ["max_tokens", "max_completion_tokens"];

    public static bool Accepts(string variable, string value) => variable switch
    {
        TokensVariable => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var tokens) && tokens is > 0 and <= MostTokens,
        FieldVariable => Fields.Contains(value),
        _ => false,
    };

    public static async Task<int> RunAsync(string path)
    {
        // The time limit of the job ends it: a model may think for minutes.
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxAnswerBytes };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Environment.GetEnvironmentVariable(KeyVariable));
        return await RunAsync(http, new Uri($"http://{Gateway.Alias}:{Gateway.Port}{path}"), "/input", Console.Out, Environment.GetEnvironmentVariable(TokensVariable), Environment.GetEnvironmentVariable(FieldVariable));
    }

    internal static async Task<int> RunAsync(HttpClient http, Uri url, string input, TextWriter output, string? tokens = null, string? field = null)
    {
        await WriteAsync(new JsonObject
        {
            ["type"] = "started",
            ["version"] = typeof(ModelQuestion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0],
        });
        // No tools and no stream: one question, one answer.
        var question = new JsonObject
        {
            ["model"] = (await ReadAsync("model.txt")).Trim(),
            ["messages"] = new JsonArray(Message("system", await ReadAsync("instructions.md")), Message("user", await ReadAsync("question.json"))),
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "answer", ["strict"] = true, ["schema"] = JsonNode.Parse(await ReadAsync("schema.json")) },
            },
            ["stream"] = false,
            // Without it a model that repeats itself keeps the server busy until the job is stopped.
            [field ?? Fields[0]] = tokens is null ? DefaultTokens : int.Parse(tokens, CultureInfo.InvariantCulture),
        };
        try
        {
            using var content = new StringContent(question.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(url, content);
            var body = await response.Content.ReadAsStringAsync();
            await WriteAsync(new JsonObject
            {
                ["type"] = "response",
                ["status"] = (int)response.StatusCode,
                ["retryAfter"] = (long?)response.Headers.RetryAfter?.Delta?.TotalSeconds,
                ["body"] = Parse(body),
            });
            return 0;
        }
        catch (HttpRequestException)
        {
            // No answer, a broken or an endless one.
            return 1;
        }

        Task<string> ReadAsync(string name) => File.ReadAllTextAsync(Path.Combine(input, name));
        Task WriteAsync(JsonObject line) => output.WriteLineAsync(line.ToJsonString());
        static JsonObject Message(string role, string text) => new() { ["role"] = role, ["content"] = text };
    }

    /// <summary>An error page is not JSON. Its status is enough.</summary>
    private static JsonNode? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
