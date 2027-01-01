using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Agents;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>
/// The APIs of three model providers. The answers come from the fake agent, so an audit with real programs has to find the same as the fake
/// agent alone. A program that only plays Codex sends plain text instead of the protocol of a vendor.
/// </summary>
internal sealed class ModelServer : IAsyncDisposable
{
    public const string Separator = "\n=====QUESTION=====\n";

    public const string Node = "node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33";

    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _asked = new(0);
    private readonly string _container;
    private readonly Task _work;
    private int _calls;

    private ModelServer(string container, string port)
    {
        _container = container;
        Port = port;
        _http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        _work = ServeAsync();
    }

    public string Port { get; }

    /// <summary>Every question gets this status instead of an answer.</summary>
    public int? Failure { get; set; }

    /// <summary>Set to let questions wait.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public int Calls => _calls;

    public static async Task<ModelServer> StartAsync(CancellationToken ct)
    {
        await ExecutorImage.DockerAsync(ct, "pull", "--quiet", Node);
        var container = await ExecutorImage.DockerAsync(ct, "create", "--publish", "8080", Node, "node", "/relay.mjs");
        await ExecutorImage.DockerAsync(ct, "cp", Path.Combine(AppContext.BaseDirectory, "Execution", "relay.mjs"), $"{container}:/relay.mjs");
        await ExecutorImage.DockerAsync(ct, "start", container);
        var port = await ExecutorImage.DockerAsync(ct, "inspect", container, "--format", "{{(index (index .NetworkSettings.Ports \"8080/tcp\") 0).HostPort}}");
        using var http = new HttpClient();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await http.GetAsync(new Uri($"http://127.0.0.1:{port}/health"), ct);
                return new ModelServer(container, port);
            }
            catch (HttpRequestException) when (attempt < 50)
            {
                await Task.Delay(100, ct);
            }
        }
    }

    /// <summary>Waits until a question has arrived.</summary>
    public Task WaitForCallAsync(CancellationToken ct) => _asked.WaitAsync(ct);

    public async ValueTask DisposeAsync()
    {
        Gate?.TrySetResult();
        await _stop.CancelAsync();
        await _work;
        await ExecutorImage.DockerAsync(CancellationToken.None, "rm", "--force", _container);
        _http.Dispose();
        _stop.Dispose();
        _asked.Dispose();
    }

    private async Task ServeAsync()
    {
        List<Task> answers = [];
        try
        {
            while (true)
            {
                answers.Add(AnswerAsync((await _http.GetFromJsonAsync<Question>("next", _stop.Token))!));
            }
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(answers);
        }
    }

    private async Task AnswerAsync(Question question)
    {
        Interlocked.Increment(ref _calls);
        _asked.Release();
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        var (status, type, text) = Failure is { } failure
            ? (failure, "application/json", """{"type":"error","error":{"type":"api_error","message":"Not now."}}""")
            : await ReplyAsync(question);
        using var content = new StringContent(text, Encoding.UTF8) { Headers = { ContentType = new MediaTypeHeaderValue(type) } };
        content.Headers.Add("X-Status", $"{status}");
        using var response = await _http.PostAsync(new Uri($"answer/{question.Id}", UriKind.Relative), content);
    }

    private static async Task<(int Status, string Type, string Text)> ReplyAsync(Question question)
    {
        if (!question.Body.StartsWith('{'))
        {
            var parts = question.Body.Split(Separator, 2);
            return (200, "text/plain", string.Concat(((object[])[
                new { type = "item.completed", item = new { type = "agent_message", text = await AskAsync(parts[0], parts[1]) } },
                new { type = "turn.completed", usage = new { input_tokens = 100, cached_input_tokens = 40, output_tokens = 7 } }]).Select(static line => JsonSerializer.Serialize(line) + "\n")));
        }

        var body = JsonElement.Parse(question.Body);
        if (question.Path.StartsWith("/v1/messages", StringComparison.Ordinal))
        {
            var answer = await AskAsync(
                string.Concat(body.GetProperty("system").EnumerateArray().Select(static item => item.GetProperty("text").GetString())),
                body.GetProperty("messages")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
            return Stream(
                new
                {
                    type = "message_start",
                    message = new
                    {
                        id = "m1",
                        type = "message",
                        role = "assistant",
                        model = "judge-1",
                        content = Array.Empty<object>(),
                        usage = new { input_tokens = 50, cache_read_input_tokens = 40, cache_creation_input_tokens = 10, output_tokens = 1 },
                    },
                },
                new { type = "content_block_start", index = 0, content_block = new { type = "tool_use", id = "t1", name = "StructuredOutput", input = new { } } },
                new { type = "content_block_delta", index = 0, delta = new { type = "input_json_delta", partial_json = answer } },
                new { type = "content_block_stop", index = 0 },
                new { type = "message_delta", delta = new { stop_reason = "tool_use" }, usage = new { output_tokens = 7 } },
                new { type = "message_stop" });
        }

        if (question.Path == "/v1/chat/completions")
        {
            var messages = body.GetProperty("messages");
            if (body.TryGetProperty("stream", out var stream) && stream.GetBoolean())
            {
                var delta = new { content = await AskAsync(Content(messages[0]), Content(messages[1])) };
                return (200, "text/event-stream", string.Concat(((object[])[
                    new { id = "c1", model = "local-1", choices = new[] { new { index = 0, delta, finish_reason = "stop" } } },
                    new { id = "c1", model = "local-1", choices = Array.Empty<object>(), usage = new { prompt_tokens = question.Body.Length / 4, completion_tokens = 7, total_tokens = (question.Body.Length / 4) + 7 } }])
                    .Select(static chunk => $"data: {JsonSerializer.Serialize(chunk)}\n\n").Append("data: [DONE]\n\n")));
            }

            return (200, "application/json", JsonSerializer.Serialize(new
            {
                model = "local-1",
                choices = new[] { new { finish_reason = "stop", message = new { content = await AskAsync(Content(messages[0]), Content(messages[1])) } } },
                usage = new { prompt_tokens = question.Body.Length / 4, completion_tokens = 7 },
            }));
        }

        var input = body.GetProperty("input");
        var text = await AskAsync(Text(input[0]), Text(input[1]));
        return Stream(
            new { type = "response.created", response = new { id = "r1" } },
            new { type = "response.output_item.done", item = new { type = "message", role = "assistant", id = "m1", content = new[] { new { type = "output_text", text } } } },
            new
            {
                type = "response.completed",
                response = new
                {
                    id = "r1",
                    usage = new { input_tokens = 100, input_tokens_details = new { cached_tokens = 40 }, output_tokens = 7, output_tokens_details = new { reasoning_tokens = 2 }, total_tokens = 107 },
                },
            });

        static string Text(JsonElement message) => message.GetProperty("content")[0].GetProperty("text").GetString()!;
        static string Content(JsonElement message) => message.GetProperty("content").GetString()!;
    }

    /// <summary>The server sees texts only, like a model. The prompt is recognized by its text.</summary>
    private static async Task<string> AskAsync(string instructions, string evidence)
    {
        var (id, version) = PromptCatalog.All.Single(item => item.Id != PromptCatalog.Rules && instructions.Contains(PromptCatalog.Text(item.Id, item.Version).Trim(), StringComparison.Ordinal));
        var request = new AgentRequest
        {
            Id = Guid.NewGuid(),
            RunId = Guid.NewGuid(),
            Instructions = new AgentInstructions(id, version, instructions),
            Evidence = evidence,
            OutputSchema = "{}",
            Timeout = TimeSpan.FromMinutes(1),
        };
        await foreach (var item in new FakeAgentProvider().ExecuteAsync(request, CancellationToken.None))
        {
            if (item is AgentEvent.Output output)
            {
                return output.Json;
            }
        }

        throw new InvalidOperationException("The fake agent has no answer.");
    }

    private static (int, string, string) Stream(params object[] events) => (200, "text/event-stream", string.Concat(events.Select(static item =>
    {
        var json = JsonSerializer.SerializeToElement(item);
        return $"event: {json.GetProperty("type").GetString()}\ndata: {json}\n\n";
    })));

    private sealed record Question(int Id, string Path, string Body);
}
