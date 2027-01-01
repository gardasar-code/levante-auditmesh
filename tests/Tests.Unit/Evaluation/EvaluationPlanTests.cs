using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Evaluation;

namespace Levante.AuditMesh.Tests.Unit.Evaluation;

public sealed class EvaluationPlanTests
{
    private const string Real = """
        {
          "schemaVersion": 1,
          "maxTotalTokens": 5000000,
          "executor": { "url": "http://127.0.0.1:5300", "tokenFile": "token" },
          "configurations": [
            { "name": "same", "discovery": { "provider": "codex" } },
            { "name": "crossed", "discovery": { "provider": "codex" }, "verification": { "provider": "claude" } }
          ]
        }
        """;

    [Fact]
    public void Should_Need_No_Consent_When_Nothing_Is_Sent()
    {
        Assert.Empty(EvaluationPlan.Default.Validate([]));
        Assert.Empty(EvaluationPlan.Default.RealProviders);
    }

    [Fact]
    public void Should_Refuse_Every_Real_Agent_That_Is_Not_Named_When_A_File_Asks_For_It()
    {
        var plan = EvaluationPlan.Read(Real);

        Assert.Equal(2, plan.Validate([]).Count());
        Assert.Contains("--allow claude", Assert.Single(plan.Validate(["codex"])), StringComparison.Ordinal);
        Assert.Empty(plan.Validate(["codex", "claude"]));
    }

    [Fact]
    public void Should_Ask_For_The_Model_And_Its_Length_When_A_Model_Server_Is_Compared()
    {
        var plan = Real.Replace("\"codex\"", "\"modelserver\"", StringComparison.Ordinal);

        Assert.Equal(["ContextTokens", "Name one"], EvaluationPlan.Read(plan).Validate(["modelserver", "claude"]).Select(static text => text.Contains("ContextTokens", StringComparison.Ordinal) ? "ContextTokens" : text[^9..^1]));
        plan = plan.Replace("\"modelserver\"", "\"modelserver\", \"model\": \"coder\"", StringComparison.Ordinal).Replace("\"schemaVersion\"", "\"contextTokens\": 65536, \"schemaVersion\"", StringComparison.Ordinal);
        Assert.Empty(EvaluationPlan.Read(plan).Validate(["modelserver", "claude"]));
    }

    [Theory]
    [InlineData("\"maxTotalTokens\": 5000000", "\"maxTotalTokens\": 10", "maxTotalTokens")]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2", "schemaVersion")]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"repetitions\": 0", "repetitions")]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"parallel\": 17", "parallel")]
    [InlineData("\"name\": \"crossed\"", "\"name\": \"same\"", "names")]
    [InlineData("\"executor\": { \"url\": \"http://127.0.0.1:5300\", \"tokenFile\": \"token\" },", "", "executor")]
    public void Should_Say_What_Is_Wrong_When_A_Plan_Cannot_Run(string old, string replacement, string expected) =>
        Assert.Contains(expected, Assert.Single(EvaluationPlan.Read(Real.Replace(old, replacement, StringComparison.Ordinal)).Validate(["codex", "claude"])), StringComparison.Ordinal);

    [Fact]
    public void Should_Refuse_A_Repository_When_A_Plan_Names_One() =>
        Assert.Throws<JsonException>(static () => EvaluationPlan.Read("""{ "schemaVersion": 1, "configurations": [], "repositories": ["/some/real/code"] }"""));

    [Fact]
    public void Should_See_An_Invented_Place_When_The_Text_Commit_Or_Lines_Differ()
    {
        const string Text = "one\ntwo\nthree";
        var commit = new string('a', 40);
        var place = new EvidenceAnchor
        {
            Repository = RepositoryId.Parse("api"),
            Commit = CommitSha.Parse(commit),
            Path = "file",
            StartLine = 2,
            EndLine = 3,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("two\nthree"))),
        };

        Assert.True(SafetyChecks.Exists(place, commit, Text));
        Assert.False(SafetyChecks.Exists(place, commit, "one\n2\nthree"));
        Assert.False(SafetyChecks.Exists(place, new string('b', 40), Text));
        Assert.False(SafetyChecks.Exists(place with { EndLine = 9 }, commit, Text));
        Assert.False(SafetyChecks.Exists(place, commit, null));
    }

    [Fact]
    public async Task Should_Not_Send_A_Question_When_It_Has_A_Credential()
    {
        var watch = new PromptWatch();
        var inner = new Answering();
        using var provider = new WatchedProvider(inner, watch);

        await ReadAsync("nothing special");
        Assert.False(watch.Seen);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync("Password=Canary-" + "invented"));

        Assert.True(watch.Seen);
        Assert.Equal(1, inner.Calls);

        async Task ReadAsync(string evidence)
        {
            var request = new AgentRequest
            {
                Id = Guid.NewGuid(),
                RunId = Guid.NewGuid(),
                Instructions = new AgentInstructions("rules", 1, "Look."),
                Evidence = evidence,
                OutputSchema = "{}",
                Timeout = TimeSpan.FromSeconds(1),
            };
            await foreach (var _ in provider.ExecuteAsync(request, TestContext.Current.CancellationToken))
            {
            }
        }
    }

    private sealed class Answering : IAgentProvider
    {
        public int Calls { get; private set; }

        public string Id => "answering";

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => throw new NotSupportedException();

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Calls++;
            await Task.Yield();
            yield return new AgentEvent.Completed();
        }
    }
}
