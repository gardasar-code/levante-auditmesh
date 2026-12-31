using System.Globalization;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Agents;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Unit.Agents;

/// <summary>Texts recorded from Codex CLI 0.180.0 in front of a server without a model.</summary>
public sealed class CodexOutputTests
{
    private const string Usage = """{"type":"turn.completed","usage":{"input_tokens":100,"cached_input_tokens":40,"cache_write_input_tokens":0,"output_tokens":7,"reasoning_output_tokens":2}}""";

    private static readonly DateTimeOffset Now = new(2026, 12, 31, 14, 13, 50, TimeSpan.Zero);

    [Fact]
    public void Should_Give_The_Last_Message_And_The_Usage_When_The_Turn_Is_Complete()
    {
        var output = Read(
            "codex-cli 0.180.0",
            """{"type":"thread.started","thread_id":"01a2cc72-9feb-7500-b074-4752835a6d6c"}""",
            """{"type":"item.completed","item":{"id":"item_0","type":"error","message":"Model metadata not found.","severity":"warning"}}""",
            """{"type":"turn.started"}""",
            """{"type":"item.completed","item":{"id":"item_1","type":"agent_message","text":"I will look at it."}}""",
            """{"type":"item.completed","item":{"id":"item_2","type":"agent_message","text":"{\"answer\":42}"}}""",
            """{"type":"something.new","later":true}""",
            Usage);

        Assert.Equal(("0.180.0", """{"answer":42}""", true, null), (output.Version, output.Answer, output.IsComplete, output.Failure));
        Assert.Equal(new AgentUsage(100, 40, 7), output.Usage);
        Assert.Null(output.Model);
    }

    [Theory]
    [InlineData("unexpected status 401 Unauthorized: Incorrect API key provided: sk-abc***, url: http://provider:8080/v1/responses", AgentFailureKind.Authentication, null)]
    [InlineData("Quota exceeded. Check your plan and billing details.", AgentFailureKind.Quota, null)]
    [InlineData("You’ve hit your usage limit. Upgrade to Pro (https://chatgpt.com/explore/pro) or try again at 3:13 PM.", AgentFailureKind.Quota, "2026-12-31T15:13:00")]
    [InlineData("You’ve hit your usage limit. Upgrade to Pro (https://chatgpt.com/explore/pro) or try again at 1:00 AM.", AgentFailureKind.Quota, "2027-01-01T01:00:00")]
    [InlineData("You’ve hit your usage limit. Try again at Jan 3rd, 2027 3:13 PM.", AgentFailureKind.Quota, "2027-01-03T15:13:00")]
    [InlineData("You’ve hit your usage limit. Try again at Jan 3rd, 2031 3:13 PM.", AgentFailureKind.Quota, null)]
    [InlineData("exceeded retry limit, last status: 429 Too Many Requests. Try again at 2026-12-31 14:14:10 UTC.", AgentFailureKind.RateLimit, "2026-12-31T14:14:10")]
    [InlineData("rate limit exceeded: Rate limit reached. Please try again in 11.054s.", AgentFailureKind.RateLimit, "2026-12-31T14:14:01.054")]
    [InlineData("rate limit exceeded: Rate limit reached. Please try again in 1m30s.", AgentFailureKind.RateLimit, "2026-12-31T14:15:20")]
    [InlineData("rate limit exceeded: Rate limit reached. Please try again in 350ms.", AgentFailureKind.RateLimit, "2026-12-31T14:13:50.350")]
    [InlineData("rate limit exceeded: Rate limit reached. Please try again in 999999999h.", AgentFailureKind.RateLimit, null)]
    [InlineData("stream disconnected before completion: Incomplete response returned, reason: content_filter", AgentFailureKind.Refusal, null)]
    [InlineData("stream disconnected before completion: error sending request", AgentFailureKind.Unavailable, null)]
    [InlineData("We’re currently experiencing high demand, which may cause temporary errors.", AgentFailureKind.Unavailable, null)]
    [InlineData("The model `gpt-test` does not exist", AgentFailureKind.Unavailable, null)]
    [InlineData("", AgentFailureKind.Unavailable, null)]
    public void Should_Name_The_Failure_When_The_Turn_Fails(string message, AgentFailureKind kind, string? until)
    {
        var output = Read("codex-cli 0.180.0", $$$"""{"type":"turn.failed","error":{"message":"{{{message}}}"}}""");

        Assert.Equal(new AgentEvent.Failed(kind, until is null ? null : DateTimeOffset.Parse(until, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)), output.Failure);
        Assert.False(output.IsComplete);
    }

    [Theory]
    [InlineData("panicked at 'something'")]
    [InlineData("{\"type\":\"turn.comp")]
    [InlineData("[]")]
    [InlineData("""{"type":7}""")]
    [InlineData("""{"no":"type"}""")]
    [InlineData("""{"type":"turn.completed","usage":{"input_tokens":"many"}}""")]
    [InlineData("""{"type":"item.completed","item":"text"}""")]
    public void Should_Not_Trust_The_Output_When_A_Line_Is_Not_As_Agreed(string line) =>
        Assert.Equal(AgentFailureKind.Malformed, Read("codex-cli 0.180.0", line, Usage).Failure?.Kind);

    [Fact]
    public void Should_Wait_For_The_End_When_An_Error_Can_Be_Repeated()
    {
        var output = Read("""{"type":"error","message":"Reconnecting... 1/5"}""", Usage);

        Assert.Null(output.Failure);
        Assert.True(output.IsComplete);
    }

    private static CodexOutput Read(params string[] lines)
    {
        var output = new CodexOutput(new FakeTimeProvider(Now));
        foreach (var line in lines)
        {
            output.Read(line);
        }

        return output;
    }
}
