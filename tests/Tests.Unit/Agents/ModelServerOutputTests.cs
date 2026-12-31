using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Agents;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class ModelServerOutputTests
{
    private const string Started = """{"type":"started","version":"0.2.0"}""";

    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Should_Take_The_Answer_The_Model_And_The_Usage_When_The_Server_Answers()
    {
        var output = Read(Started, Response(200, """
            {"model":"coder-32b","choices":[{"finish_reason":"stop","message":{"content":"{\"a\":1}","refusal":null}}],
             "usage":{"prompt_tokens":100,"prompt_tokens_details":{"cached_tokens":40},"completion_tokens":7}}
            """));

        Assert.True(output.IsComplete);
        Assert.Null(output.Failure);
        Assert.Equal(("0.2.0", "coder-32b", """{"a":1}""", new AgentUsage(100, 40, 7)), (output.Version, output.Model, output.Answer, output.Usage));
    }

    [Theory]
    [InlineData("""{"choices":[{"finish_reason":"stop","message":{"content":"{}"}}]}""")]
    [InlineData("""{"model":null,"usage":null,"choices":[{"finish_reason":"stop","message":{"content":"{}"}}]}""")]
    public void Should_Leave_Out_What_Is_Not_Known_When_The_Server_Does_Not_Say_It(string body)
    {
        var output = Read(Started, Response(200, body));

        Assert.Equal(("{}", null, null, null), (output.Answer, output.Model, output.Usage, output.Failure));
    }

    [Fact]
    public void Should_Not_Trust_The_Answer_When_The_Server_Read_Only_A_Part_Of_The_Question()
    {
        const string body = """{"choices":[{"finish_reason":"stop","message":{"content":"{}"}}],"usage":{"prompt_tokens":4096,"completion_tokens":7}}""";

        Assert.Equal(new AgentEvent.Failed(AgentFailureKind.TooLong), Read(200_000, Started, Response(200, body)).Failure);
        Assert.Null(Read(40_000, Started, Response(200, body)).Failure);
    }

    [Theory]
    [InlineData("""{"choices":[{"finish_reason":"stop","message":{"content":null,"refusal":"No."}}]}""", AgentFailureKind.Refusal)]
    [InlineData("""{"choices":[{"finish_reason":"content_filter","message":{"content":""}}]}""", AgentFailureKind.Refusal)]
    [InlineData("""{"choices":[{"finish_reason":"length","message":{"content":"{\"cand"}}]}""", AgentFailureKind.Malformed)]
    [InlineData("""{"choices":[{"finish_reason":"tool_calls","message":{"content":null}}]}""", AgentFailureKind.Malformed)]
    [InlineData("""{"choices":[]}""", AgentFailureKind.Malformed)]
    [InlineData("""{"object":"error"}""", AgentFailureKind.Malformed)]
    [InlineData("null", AgentFailureKind.Malformed)]
    [InlineData("[1]", AgentFailureKind.Malformed)]
    public void Should_Not_Accept_The_Answer_When_It_Is_Not_Whole(string body, AgentFailureKind expected)
    {
        var output = Read(Started, Response(200, body));

        Assert.Equal((expected, null), (output.Failure?.Kind, output.Answer));
    }

    /// <summary>Servers of many authors write their errors in different ways.</summary>
    [Theory]
    [InlineData(401, """{"error":"Unauthorized"}""", AgentFailureKind.Authentication)]
    [InlineData(403, "null", AgentFailureKind.Authentication)]
    [InlineData(402, "{}", AgentFailureKind.Quota)]
    [InlineData(429, """{"error":{"message":"You exceeded your current quota.","type":"insufficient_quota","code":"insufficient_quota"}}""", AgentFailureKind.Quota)]
    [InlineData(429, """{"error":{"message":"Slow down.","type":"requests","code":null}}""", AgentFailureKind.RateLimit)]
    [InlineData(413, "null", AgentFailureKind.TooLong)]
    [InlineData(400, """{"error":{"message":"Too long.","code":"context_length_exceeded"}}""", AgentFailureKind.TooLong)]
    [InlineData(400, """{"error":{"message":"You passed 9000 input tokens.","type":"BadRequestError","param":"input_tokens","code":400}}""", AgentFailureKind.TooLong)]
    [InlineData(400, """{"object":"error","message":"This model's maximum context length is 8192 tokens.","code":400}""", AgentFailureKind.TooLong)]
    [InlineData(400, """{"error":{"code":400,"message":"the request exceeds the available context size","type":"exceed_context_size_error"}}""", AgentFailureKind.TooLong)]
    [InlineData(400, """{"error":{"message":"Filtered.","code":"content_filter"}}""", AgentFailureKind.Refusal)]
    [InlineData(400, """{"error":"response_format is not supported"}""", AgentFailureKind.Unsupported)]
    [InlineData(404, """{"error":{"message":"The model `x` does not exist.","type":"NotFoundError","code":404}}""", AgentFailureKind.Unsupported)]
    [InlineData(422, """[{"loc":["body"]}]""", AgentFailureKind.Unsupported)]
    [InlineData(500, """{"error":{"message":"context length"}}""", AgentFailureKind.Unavailable)]
    [InlineData(503, "null", AgentFailureKind.Unavailable)]
    [InlineData(302, "null", AgentFailureKind.Unavailable)]
    public void Should_Name_The_Failure_When_The_Server_Refuses(int status, string body, AgentFailureKind expected) =>
        Assert.Equal(new AgentEvent.Failed(expected), Read(Started, Response(status, body)).Failure);

    [Theory]
    [InlineData("120", 120)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("999999999", null)]
    [InlineData("null", null)]
    public void Should_Wait_As_Long_As_The_Server_Asks_When_That_Makes_Sense(string retryAfter, int? seconds) =>
        Assert.Equal(
            new AgentEvent.Failed(AgentFailureKind.RateLimit, seconds is { } value ? Now.AddSeconds(value) : null),
            Read(Started, $$"""{"type":"response","status":429,"retryAfter":{{retryAfter}},"body":null}""").Failure);

    [Fact]
    public void Should_Have_An_Adapter_When_The_Catalog_Names_A_Provider_That_Sends_Something() =>
        Assert.Equal(ProviderCatalog.All.Where(static item => item.Kind != ProviderKind.BuiltIn).Select(static item => item.Id).Order(), PipelineExtensions.Adapters.Keys.Order());

    private static string Response(int status, string body) => $$"""{"type":"response","status":{{status}},"retryAfter":null,"body":{{body.ReplaceLineEndings(" ")}}}""";

    private static ModelServerOutput Read(params string[] lines) => Read(1000, lines);

    private static ModelServerOutput Read(long questionBytes, params string[] lines)
    {
        var output = new ModelServerOutput(questionBytes, new FakeTimeProvider(Now));
        foreach (var line in lines)
        {
            output.Read(line);
        }

        return output;
    }
}
