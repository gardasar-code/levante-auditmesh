using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Agents;

namespace Levante.AuditMesh.Tests.Unit.Agents;

/// <summary>Messages recorded from Claude Code 2.1.358 in front of a server without a model, without the fields that are not read.</summary>
public sealed class ClaudeOutputTests
{
    private const string Init = """{"type":"system","subtype":"init","tools":["StructuredOutput"],"model":"claude-test-1","claude_code_version":"2.1.358"}""";
    private const string Usage = """{"input_tokens":60,"cache_creation_input_tokens":10,"cache_read_input_tokens":40,"output_tokens":7}""";

    [Fact]
    public void Should_Give_The_Checked_Answer_And_The_Real_Model_When_The_Result_Comes()
    {
        var output = Read(
            """{"type":"system","subtype":"ui_invalidate","event":"ui.render"}""",
            Init,
            """{"type":"assistant","message":{"model":"claude-real-1","content":[{"type":"tool_use","id":"t1","name":"StructuredOutput","input":{"answer":42}}]}}""",
            """{"type":"user","message":{"role":"user","content":[]}}""",
            Result("""
                "subtype":"success","is_error":false,"api_error_status":null,"stop_reason":"tool_use","result":"{\"answer\":42}","structured_output":{"answer":42}
                """));

        Assert.Equal(("2.1.358", "claude-real-1", """{"answer":42}""", true, null), (output.Version, output.Model, output.Answer, output.IsComplete, output.Failure));
        // The parts from the cache belong to the input here as with other providers.
        Assert.Equal(new AgentUsage(110, 40, 7), output.Usage);
    }

    [Fact]
    public void Should_Have_No_Answer_When_The_Model_Only_Talks()
    {
        var output = Read(Init, Result(""" "subtype":"success","is_error":false,"stop_reason":"end_turn","result":"No." """));

        Assert.Equal((null, true, null), (output.Answer, output.IsComplete, output.Failure));
    }

    [Theory]
    [InlineData("authentication_failed", """ "subtype":"success","api_error_status":401,"stop_reason":"stop_sequence","result":"Invalid API key" """, AgentFailureKind.Authentication)]
    [InlineData("authentication_failed", """ "subtype":"success","api_error_status":403,"stop_reason":"stop_sequence","result":"API Error: 403 not allowed" """, AgentFailureKind.Authentication)]
    [InlineData("billing_error", """ "subtype":"success","api_error_status":400,"stop_reason":"stop_sequence","result":"Credit balance is too low" """, AgentFailureKind.Quota)]
    [InlineData("rate_limit", """ "subtype":"success","api_error_status":429,"stop_reason":"stop_sequence","result":"API Error: Request rejected (429)" """, AgentFailureKind.RateLimit)]
    [InlineData("server_error", """ "subtype":"success","api_error_status":529,"stop_reason":"stop_sequence","result":"API Error: 529 Overloaded." """, AgentFailureKind.Unavailable)]
    [InlineData("server_error", """ "subtype":"success","api_error_status":null,"stop_reason":"stop_sequence","result":"Connection was lost" """, AgentFailureKind.Unavailable)]
    [InlineData("model_not_found", """ "subtype":"success","api_error_status":404,"stop_reason":"stop_sequence","result":"There's an issue with the model" """, AgentFailureKind.Unavailable)]
    [InlineData("invalid_request", """ "subtype":"success","api_error_status":null,"stop_reason":"refusal","result":"API Error: safeguards flagged this message" """, AgentFailureKind.Refusal)]
    [InlineData(null, """ "subtype":"error_max_structured_output_retries","stop_reason":"tool_use","errors":["Failed to provide valid structured output"] """, AgentFailureKind.Malformed)]
    [InlineData(null, """ "subtype":"error_during_execution","stop_reason":null,"errors":["Something"] """, AgentFailureKind.Unavailable)]
    public void Should_Name_The_Failure_When_The_Result_Is_An_Error(string? error, string result, AgentFailureKind kind)
    {
        var message = $$$"""{"type":"assistant","message":{"model":"<synthetic>","content":[]},"error":{{{(error is null ? "null" : $"\"{error}\"")}}}}""";

        var output = Read(Init, message, Result($"{result},\"is_error\":true"));

        Assert.Equal(new AgentEvent.Failed(kind), output.Failure);
        Assert.Equal((false, null), (output.IsComplete, output.Model));
        Assert.NotNull(output.Usage);
    }

    [Fact]
    public void Should_Know_When_To_Come_Back_When_The_Spending_Limit_Is_Reached()
    {
        var output = Read(Init, Result("""
            "subtype":"success","is_error":true,"api_error_status":429,"stop_reason":"stop_sequence",
            "result":"API Error: Request rejected (429) · You have reached your specified API usage limits. You will regain access on 2027-01-01 at 00:00 UTC."
            """));

        Assert.Equal(new AgentEvent.Failed(AgentFailureKind.Quota, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), output.Failure);
    }

    [Theory]
    [InlineData("Segmentation fault")]
    [InlineData("""{"type":"result","subtype":"success"}""")]
    [InlineData("""{"type":"assistant"}""")]
    [InlineData("null")]
    public void Should_Not_Trust_The_Output_When_A_Line_Is_Not_As_Agreed(string line) =>
        Assert.Equal(AgentFailureKind.Malformed, Read(Init, line).Failure?.Kind);

    private static string Result(string fields) => $$"""{"type":"result","usage":{{Usage}},{{fields}}}""";

    private static ClaudeOutput Read(params string[] lines)
    {
        var output = new ClaudeOutput();
        foreach (var line in lines)
        {
            output.Read(line);
        }

        return output;
    }
}
