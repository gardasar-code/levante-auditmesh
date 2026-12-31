using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Reports;

public sealed class MarkdownReportTests
{
    [Theory]
    [InlineData("a\n# b", "a \\# b")]
    [InlineData("[x](https://evil.example)", "\\[x\\]\\(https&#58;//evil.example\\)")]
    [InlineData("<img src=x>", "&lt;img src=x&gt;")]
    [InlineData("@somebody www.evil.example", "&#64;somebody www&#46;evil.example")]
    [InlineData("a | b `c`", "a \\| b \\`c\\`")]
    public void Should_Stay_Plain_Text_When_The_Text_Contains_Markup(string text, string expected) => Assert.Equal(expected, MarkdownReport.Escape(text));

    [Fact]
    public void Should_Stay_One_Row_When_A_Contract_Has_Hostile_Names()
    {
        var place = new SchemaPlace(RepositoryId.Parse("orders-api"), CommitSha.Parse(new string('a', 40)), "a|b.json", 1, "id", null);
        var comparison = new ContractComparison
        {
            Basis = ComparisonBasis.EarlierCommit,
            Result = Compatibility.Breaking,
            Before = place,
            Changes = [.. Enumerable.Range(0, 7).Select(static item => new ContractChange(Compatibility.Breaking, "x | y", Sample.Hostile)), new(Compatibility.Compatible, "z", "New.")],
            MoreChanges = 3,
        };

        var text = MarkdownReport.Write(Sample.Report() with { Contracts = [new ReportContract(null, place.Repository, ContractType.Http, "GET /a|b", comparison)] });

        var row = Assert.Single(text.Split('\n'), static line => line.Contains("GET /a", StringComparison.Ordinal));
        Assert.Contains("| breaking |", row);
        Assert.Contains("| gone |", row);
        Assert.EndsWith(" And 5 more. |", row);
        Assert.DoesNotContain("https://", row);
        Assert.Equal(8, row.Replace("\\|", string.Empty, StringComparison.Ordinal).Count(static symbol => symbol == '|'));
    }

    [Fact]
    public void Should_Keep_Unknown_Tokens_And_Estimates_Apart_When_Usage_Is_Summed()
    {
        var usage = AuditQueries.Summarize([Call(100, null), Call(20, null), Call(null, null)]);

        var item = Assert.Single(usage);
        Assert.Equal((3, 3, 120L, null, null, 1_500L), (item.Calls, item.CallsWithoutUsage, item.InputTokens, item.CachedInputTokens, item.OutputTokens, item.EstimatedTokens));
        var complete = Assert.Single(AuditQueries.Summarize([Call(100, 7), Call(null, null)]));
        Assert.Equal((2, 1, 100L, 7L, 500L), (complete.Calls, complete.CallsWithoutUsage, complete.InputTokens, complete.OutputTokens, complete.EstimatedTokens));

        static AgentExecution Call(long? input, long? output) => new()
        {
            Id = Guid.NewGuid(),
            RunId = Guid.Empty,
            Stage = RunStage.Analyze,
            TaskKey = "k",
            Provider = "p",
            Prompt = "x",
            PromptVersion = 1,
            InstructionsHash = "h",
            EvidenceHash = "h",
            SchemaVersion = 1,
            StartedAt = default,
            FinishedAt = default,
            InputTokens = input,
            OutputTokens = output,
            CountedTokens = 500,
        };
    }
}
