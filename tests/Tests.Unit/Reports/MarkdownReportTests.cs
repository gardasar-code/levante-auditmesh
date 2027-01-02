using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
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
    public void Should_Say_What_Speaks_Against_A_Finding_And_What_Is_Undecided()
    {
        var report = Sample.Report();
        var finding = report.Findings[0];
        var undecided = new RunStatementView
        {
            Id = Guid.Empty,
            Status = CandidateStatus.Inconclusive,
            Unit = "u",
            Finding = null,
            Rule = "correctness.race",
            Title = "Two writers " + Sample.Hostile,
            Severity = Severity.Medium,
            RootCause = "c",
            Trigger = "t",
            Impact = "i",
            Reason = "The caller is not known.",
            Missing = ["The caller."],
            Places = finding.Statement.Places,
        };
        report = report with
        {
            Findings = [finding with { Statement = finding.Statement with { Assumptions = ["The cache is empty."], CounterEvidence = ["A test covers it."] } }],
            Undecided = [undecided],
            Coverage = report.Coverage with { Candidates = report.Coverage.Candidates with { Inconclusive = 3 }, Elsewhere = 1, Profiles = [new ProfileCoverage("security", new UnitCounts(0, 3, 0, 1, 0))] },
        };

        var text = MarkdownReport.Write(report);

        Assert.Contains("- **Against it:** A test covers it.\n", text);
        Assert.Contains("- **Taken for granted:** The cache is empty.\n", text);
        Assert.Contains("## Undecided statements: 3\n", text);
        Assert.Contains("- **medium: Two writers ", text);
        Assert.Contains("  - Why: The caller is not known.\n  - Would settle it: The caller.\n- And 2 more.\n", text);
        Assert.Contains("- Looked for: security (3 of 4 units)\n", text);
        Assert.Contains("1 were checked with the same content by another audit", text);
        Assert.DoesNotContain("https://", text);
    }

    [Fact]
    public void Should_Say_That_No_Agent_Was_Called_When_Nothing_Has_Changed()
    {
        var report = Sample.Report();

        var text = MarkdownReport.Write(report with { Coverage = report.Coverage with { Units = new UnitCounts(0, 0, 4, 0, 0) } });

        Assert.Contains("No agent was called: nothing has changed since an earlier check", text);
    }

    [Fact]
    public void Should_Name_The_Configured_Model_Only_When_There_Is_No_Doubt()
    {
        UsageView[] usage = [new() { Provider = "local", Model = null, Stage = RunStage.Analyze, Calls = 1, FailedCalls = 0, CallsWithoutUsage = 1, InputTokens = null, CachedInputTokens = null, OutputTokens = null, EstimatedTokens = 5, Seconds = 1 }];
        AgentChoice small = new() { Provider = "local", Model = "small" };
        var report = Sample.Report() with { Usage = usage, Links = new LinkCounts(1, 0, 0, 2, 3) };

        Assert.Contains("| local | not reported, the settings ask for small |", MarkdownReport.Write(report with { Agents = [small, new() { Provider = "other" }] }));
        Assert.Contains("| local | not reported |", MarkdownReport.Write(report with { Agents = [small, small with { Model = "large" }] }));
        Assert.Contains("2 unknown. Offered without a known consumer: 3", MarkdownReport.Write(report));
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
