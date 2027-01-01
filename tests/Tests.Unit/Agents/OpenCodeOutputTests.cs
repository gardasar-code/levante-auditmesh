using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Sandbox;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Unit.Agents;

/// <summary>The lines were recorded from OpenCode 1.19.6.</summary>
public sealed class OpenCodeOutputTests
{
    private const string Version = "1.19.6";
    private const string Start = """{"type":"step_start","timestamp":1,"sessionID":"s1","part":{"type":"step-start"}}""";

    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Should_Take_The_Answer_And_Count_Thinking_And_Cache_When_The_Program_Answers()
    {
        var output = Read(Version, Start, Text("""{\"a\":"""), Text("1}"), End("stop", """{"total":276,"input":87,"output":8,"reasoning":141,"cache":{"write":0,"read":40}}"""));

        Assert.True(output.IsComplete);
        Assert.Equal((Version, null, """{"a":1}""", new AgentUsage(127, 40, 149), null), (output.Version, output.Model, output.Answer, output.Usage, output.Failure));
    }

    [Theory]
    [InlineData("""```json\n{\"a\":1}\n```""", """{"a":1}""")]
    [InlineData("""\n```\n{\"a\":1}\n```\n""", """{"a":1}""")]
    [InlineData("""Here it is:\n```json\n{\"a\":1}\n```""", "Here it is:\n```json\n{\"a\":1}\n```")]
    public void Should_Take_Off_Only_A_Fence_Around_The_Whole_Answer_When_The_Model_Writes_Markdown(string text, string expected) =>
        Assert.Equal(expected, Read(Version, Text(text), End("stop")).Answer);

    [Fact]
    public void Should_Report_Unknown_Usage_When_The_Server_Did_Not_Count() =>
        Assert.Null(Read(Version, Text("{}"), End("stop", """{"total":0,"input":0,"output":0,"reasoning":0,"cache":{"write":0,"read":0}}""")).Usage);

    [Fact]
    public void Should_Not_Trust_The_Answer_When_The_Server_Read_Only_A_Part_Of_The_Question() =>
        Assert.Equal(new AgentEvent.Failed(AgentFailureKind.TooLong), Read(200_000, Version, Text("{}"), End("stop", """{"input":4096,"output":7}""")).Failure);

    [Theory]
    [InlineData("content-filter", AgentFailureKind.Refusal)]
    [InlineData("length", AgentFailureKind.Malformed)]
    [InlineData("tool-calls", AgentFailureKind.Malformed)]
    [InlineData("unknown", AgentFailureKind.Malformed)]
    public void Should_Not_Accept_The_Answer_When_It_Did_Not_End_Normally(string reason, AgentFailureKind expected)
    {
        var output = Read(Version, Text("{}"), End(reason));

        Assert.Equal((expected, null, false), (output.Failure?.Kind, output.Answer, output.IsComplete));
    }

    [Fact]
    public void Should_Have_No_Answer_When_The_Model_Said_Nothing()
    {
        var output = Read(Version, Start, End("stop"));

        Assert.Equal((null, null, true), (output.Answer, output.Failure, output.IsComplete));
    }

    [Theory]
    [InlineData(401, null, "null", AgentFailureKind.Authentication, null)]
    [InlineData(429, 120L, """{"error":{"message":"Rate limit reached."}}""", AgentFailureKind.RateLimit, 120)]
    [InlineData(429, null, """{"error":{"code":"insufficient_quota"}}""", AgentFailureKind.Quota, null)]
    [InlineData(400, null, """{"error":{"code":"context_length_exceeded"}}""", AgentFailureKind.TooLong, null)]
    [InlineData(404, null, "<html>", AgentFailureKind.Unsupported, null)]
    [InlineData(502, null, "", AgentFailureKind.Unavailable, null)]
    public void Should_Name_The_Failure_When_The_Gateway_Wrapped_It(int status, long? retryAfter, string body, AgentFailureKind expected, int? seconds)
    {
        var wrapped = ProviderFailure.Create(status, retryAfter, System.Text.Encoding.UTF8.GetBytes(body)).Wrap();
        var message = System.Text.Json.JsonElement.Parse(wrapped).GetProperty("error").GetProperty("message").GetString();

        Assert.Equal(new AgentEvent.Failed(expected, seconds is { } value ? Now.AddSeconds(value) : null), Read(Version, Error(message!)).Failure);
        // The program looks for such words and would repeat the call.
        Assert.DoesNotContain("limit", wrapped, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Too many requests")]
    [InlineData("auditmesh:no-base64")]
    [InlineData("auditmesh:bm8ganNvbg==")]
    public void Should_Count_As_Not_Available_When_The_Failure_Is_Not_Known(string message) =>
        Assert.Equal(new AgentEvent.Failed(AgentFailureKind.Unavailable), Read(Version, Error(message)).Failure);

    [Theory]
    [InlineData("ContentFilterError", AgentFailureKind.Refusal)]
    [InlineData("ContextOverflowError", AgentFailureKind.TooLong)]
    [InlineData("UnknownError", AgentFailureKind.Unavailable)]
    public void Should_Name_The_Failure_When_The_Program_Found_It(string name, AgentFailureKind expected) =>
        Assert.Equal(new AgentEvent.Failed(expected), Read(Version, $$$"""{"type":"error","error":{"name":"{{{name}}}","data":{"message":"m"} } }""").Failure);

    private static string Text(string text) => $$$"""{"type":"text","part":{"type":"text","text":"{{{text}}}"}}""";

    private static string End(string reason, string tokens = """{"input":100,"output":7}""") => $$$"""{"type":"step_finish","part":{"type":"step-finish","reason":"{{{reason}}}","tokens":{{{tokens}}},"cost":0}}""";

    private static string Error(string message) => $$$"""{"type":"error","error":{"name":"APIError","data":{"statusCode":424,"message":"{{{message}}}"} } }""";

    private static OpenCodeOutput Read(params string[] lines) => Read(100, lines);

    private static OpenCodeOutput Read(long questionBytes, params string[] lines)
    {
        var output = new OpenCodeOutput(questionBytes, new FakeTimeProvider(Now));
        foreach (var line in lines)
        {
            output.Read(line);
        }

        return output;
    }
}
