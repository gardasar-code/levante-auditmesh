using System.Text.Json;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class AgentAnswerTests
{
    private const string Valid =
        """
        {
          "schemaVersion": 1,
          "candidates": [{
            "rule": "reliability.lost-update", "title": "Two calls take one item", "severity": "medium", "confidence": "high",
            "rootCause": "Read and write are separate.", "expected": "One wins.", "observed": "Both win.", "trigger": "Two calls.", "impact": "Sold twice.",
            "assumptions": [], "counterEvidence": ["No lock around it."],
            "evidence": [{"repository": "api", "path": "src/Stock.cs", "symbol": "Stock.Take", "startLine": 1, "endLine": 2}]
          }],
          "openQuestions": ["Is it called in parallel?"],
          "notInspected": [{"path": "a.cs", "reason": "Too long."}]
        }
        """;

    [Fact]
    public void Should_Read_The_Answer_When_It_Follows_The_Contract()
    {
        var batch = AgentAnswer.ParseCandidates(Valid, AuditProfiles.Reliability);

        Assert.Equal("src/Stock.cs", Assert.Single(Assert.Single(batch.Candidates).Evidence).Path);
        Assert.Empty(AgentAnswer.ParseCandidates("""{"schemaVersion":1,"candidates":[]}""", AuditProfiles.Security).Candidates);
    }

    [Theory]
    [InlineData("rule")]
    [InlineData("trigger")]
    [InlineData("impact")]
    [InlineData("counterEvidence")]
    [InlineData("evidence")]
    [InlineData("severity")]
    public void Should_Refuse_When_A_Required_Part_Is_Missing(string property)
    {
        Refused(candidate => candidate.Remove(property));
        Refused(candidate => candidate[property] = null);
    }

    [Fact]
    public void Should_Refuse_When_A_Value_Is_Not_Acceptable()
    {
        Refused(static candidate => candidate["rule"] = "reliability.my-own-rule");
        Refused(static candidate => candidate["rule"] = "security.injection");
        Refused(static candidate => candidate["severity"] = "terrible");
        Refused(static candidate => candidate["severity"] = 3);
        Refused(static candidate => candidate["trigger"] = "  ");
        Refused(static candidate => candidate["title"] = new string('a', 201));
        Refused(static candidate => candidate["counterEvidence"] = new JsonArray());
        Refused(static candidate => candidate["evidence"] = new JsonArray());
        Refused(static candidate => candidate["priority"] = "high");
        Refused(static candidate => candidate["evidence"]![0]!["startLine"] = 0);
        Refused(static candidate => candidate["evidence"]![0]!["endLine"] = 0);
        Refused(static candidate => candidate["evidence"]![0]!["endLine"] = 1000);
        Refused(static candidate => candidate["evidence"]![0]!["startLine"] = "1");
        Refused(static candidate => candidate["evidence"]![0]!["repository"] = "../api");
        Refused(static candidate => candidate["evidence"]![0]!.AsObject().Remove("symbol"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("I found nothing.")]
    [InlineData("{}")]
    [InlineData("""{"schemaVersion":2,"candidates":[]}""")]
    [InlineData("""{"schemaVersion":1,"candidates":[],"candidates":[]}""")]
    [InlineData("""{"schemaVersion":1,"candidates":[]} and more""")]
    public void Should_Refuse_When_The_Document_Is_Malformed(string json) => Refused(json);

    [Fact]
    public void Should_Refuse_When_The_Answer_Is_Too_Large()
    {
        Refused($$"""{"schemaVersion":1,"candidates":[],"openQuestions":["{{new string('a', AgentAnswer.MaxBytes)}}"]}""");
        var root = JsonNode.Parse(Valid)!;
        var item = root["candidates"]![0]!;
        root["candidates"] = new JsonArray([.. Enumerable.Range(0, 51).Select(_ => item.DeepClone())]);
        Refused(root.ToJsonString());
    }

    [Fact]
    public void Should_Describe_The_Answer_When_The_Schema_Is_Made()
    {
        var schema = JsonNode.Parse(AgentAnswer.Schema<CandidateBatch>())!;

        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        var candidate = schema["properties"]!["candidates"]!["items"]!;
        Assert.Contains("counterEvidence", candidate["required"]!.AsArray().Select(static item => item!.GetValue<string>()));
        Assert.Contains("medium", candidate["properties"]!["severity"]!["enum"]!.AsArray().Select(static item => item!.GetValue<string>()));
        Assert.Equal("string", candidate["properties"]!["evidence"]!["items"]!["properties"]!["repository"]!["type"]!.GetValue<string>());
    }

    /// <summary>A model that is held to a schema writes its conclusion where the schema has it, with or without reasons.</summary>
    [Fact]
    public void Should_Ask_For_The_Reasons_Before_The_Conclusion_When_The_Schema_Is_Made()
    {
        Assert.Equal(["schemaVersion", "considered", "candidates"], Names<CandidateBatch>().Take(3));
        Assert.Equal(["schemaVersion", "reasoning", "verdict"], Names<VerificationAnswer>().Take(3));
        Assert.Equal(["schemaVersion", "reason", "feasible"], Names<TestProposal>().Take(3));
        Assert.Equal(["schemaVersion", "reason", "feasible"], Names<RepairProposal>().Take(3));

        static IEnumerable<string> Names<T>() => JsonNode.Parse(AgentAnswer.Schema<T>())!["properties"]!.AsObject().Select(static item => item.Key);
    }

    /// <summary>What providers accept that hold the model to a schema.</summary>
    [Fact]
    public void Should_Use_Only_The_Common_Part_When_The_Schema_Is_Made()
    {
        foreach (var schema in (string[])[AgentAnswer.Schema<CandidateBatch>(), AgentAnswer.Schema<VerificationAnswer>()])
        {
            Assert.DoesNotContain("$ref", schema, StringComparison.Ordinal);
            Check(JsonNode.Parse(schema)!.AsObject());
        }

        static void Check(JsonObject node)
        {
            Assert.True(node.ContainsKey("type"), node.ToJsonString());
            if (node["items"] is JsonObject items)
            {
                Check(items);
            }

            if (node["properties"] is JsonObject properties)
            {
                Assert.False(node["additionalProperties"]!.GetValue<bool>());
                Assert.Equal(properties.Select(static item => item.Key), node["required"]!.AsArray().Select(static item => item!.GetValue<string>()));
                foreach (var (_, value) in properties)
                {
                    Check(value!.AsObject());
                }
            }
        }
    }

    private static void Refused(Action<JsonObject> change)
    {
        var root = JsonNode.Parse(Valid)!;
        change(root["candidates"]![0]!.AsObject());
        Refused(root.ToJsonString());
    }

    private static void Refused(string json)
    {
        var exception = Assert.Throws<MalformedAnswerException>(() => AgentAnswer.ParseCandidates(json, AuditProfiles.Reliability));
        Assert.DoesNotContain("my-own-rule", exception.Message);
        Assert.InRange(exception.Message.Length, 1, 200);
    }
}
