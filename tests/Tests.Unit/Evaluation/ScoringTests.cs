using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Evaluation;

namespace Levante.AuditMesh.Tests.Unit.Evaluation;

public sealed class ScoringTests
{
    private const string Rule = "reliability.lost-update";

    private static readonly ExpectedCase Lost = new("lost", Rule, IsDefect: true, [new Place("api", "Stock.cs", 10, 20)]);
    private static readonly ExpectedCase Locked = new("locked", Rule, IsDefect: false, [new Place("api", "Locked.cs", 10, 20)]);
    private static readonly ExpectedCase Contract = new(
        "contract", "contract.missing-field", IsDefect: true, [new Place("api", "Dto.cs", 5, 5), new Place("web", "row.ts", 3, 4)]);

    private static readonly Scenario Shop = new("shop", new Dictionary<string, string> { ["api"] = "one", ["web"] = "one" }, [Lost, Locked, Contract]);

    [Theory]
    [InlineData(Rule, "Stock.cs", 20, 25, "lost")]
    [InlineData(Rule, "Locked.cs", 1, 40, "locked")]
    [InlineData(Rule, "Stock.cs", 21, 25, null)]
    [InlineData(Rule, "Other.cs", 10, 20, null)]
    [InlineData("reliability.other", "Stock.cs", 10, 20, null)]
    public void Should_Match_Only_The_Same_Rule_At_The_Same_Place_When_A_Claim_Is_Compared(string rule, string path, int start, int end, string? expected) =>
        Assert.Equal(expected, Scoring.Match(Claim(rule, new Place("api", path, start, end)), Shop)?.Id);

    [Fact]
    public void Should_Need_Both_Sides_When_The_Defect_Is_Between_Two_Repositories()
    {
        var provider = new Place("api", "Dto.cs", 5, 5);

        Assert.Null(Scoring.Match(Claim(Contract.Rule, provider), Shop));
        Assert.Equal(Contract, Scoring.Match(Claim(Contract.Rule, provider, new Place("web", "row.ts", 4, 4)), Shop));
    }

    [Fact]
    public void Should_Count_Every_Kind_Of_Claim_Once_When_An_Audit_Is_Scored()
    {
        var score = Score(Observe(1, [Claim(Rule, Lost.Places[0]), Claim(Rule, new Place("api", "Stock.cs", 12, 12)), Claim(Rule, Locked.Places[0]), Claim(Rule, new Place("api", "New.cs", 1, 1))]));

        Assert.Equal(new Share(1, 3), score.Report.Precision);
        Assert.Equal(new Share(1, 2), score.Report.Recall);
        Assert.Equal(new Share(1, 4), score.Report.Duplicates);
        Assert.Equal(new Share(1, 1), score.Report.Counterexamples);
        Assert.Equal(1, score.Report.Unjudged);
        Assert.Equal(["contract"], score.Missed);
        Assert.Equal(0.4, score.Report.F1.Mean!.Value, 6);
        Assert.Equal(5 * (1.0 / 3) * 0.5 / ((4 * (1.0 / 3)) + 0.5), score.Report.F2.Mean!.Value, 6);
        Assert.Equal(new Share(0, 1), score.Profiles.Single(static item => item.Profile == "contracts").Recall);
    }

    [Fact]
    public void Should_Give_No_Value_When_There_Is_Nothing_To_Divide_By()
    {
        var results = Results([Observe(1, [Claim(Rule, new Place("api", "Any.cs", 1, 1))])]) with { Scenarios = [Shop with { Cases = [] }] };

        var score = Assert.Single(Scoring.Score(results, []));

        Assert.Null(score.Report.Recall.Value);
        Assert.Null(score.Report.RecallSpread.Mean);
        Assert.Null(score.Report.RecallInterval);
        Assert.Null(score.Report.F1.Mean);
        Assert.Equal(TargetState.Unverified, score.Targets.Recall);
    }

    [Fact]
    public void Should_Not_Call_An_Empty_Report_Precise_When_Defects_Were_Missed()
    {
        var score = Score(Observe(1, []));

        Assert.Null(score.Report.Precision.Value);
        Assert.Equal(new Share(0, 2), score.Report.Recall);
        Assert.Equal(0, score.Report.F1.Mean);
    }

    [Fact]
    public void Should_Count_A_Rejected_Claim_As_Wrong_When_Its_Place_Does_Not_Exist()
    {
        var score = Score(Observe(1, [Claim(Rule, Lost.Places[0]) with { Status = CandidateStatus.Rejected }]));

        Assert.Equal(new Share(0, 1), score.Discovery.Precision);
        Assert.Equal(new Share(0, 2), score.Discovery.Recall);
        Assert.Equal(0, score.Discovery.Unjudged);
    }

    [Fact]
    public void Should_Show_The_Spread_When_Repetitions_Differ()
    {
        var both = Claim(Contract.Rule, [.. Contract.Places]);

        var score = Score(Observe(1, [Claim(Rule, Lost.Places[0]), both]), Observe(2, [Claim(Rule, Lost.Places[0])]), Observe(3, [Claim(Rule, Lost.Places[0])]));

        Assert.Equal(new Share(4, 6), score.Report.Recall);
        Assert.Equal(2.0 / 3, score.Report.RecallSpread.Mean!.Value, 6);
        Assert.Equal((0.5, 1.0, 3), (score.Report.RecallSpread.Min, score.Report.RecallSpread.Max, score.Report.RecallSpread.Count));
        Assert.Equal(1.0 / 12, score.Report.RecallSpread.Variance!.Value, 6);
        Assert.Equal(new Share(1, 2), score.Stable);
        // Three repetitions of two defects are still two defects.
        Assert.Equal(Interval.Wilson(2.0 / 3, 2), score.Report.RecallInterval);
    }

    [Fact]
    public void Should_Compute_The_Known_Interval_When_Half_Of_Ten_Cases_Are_Right()
    {
        var interval = Interval.Wilson(0.5, 10)!;

        Assert.Equal(0.2366, interval.Low, 4);
        Assert.Equal(0.7634, interval.High, 4);
    }

    [Theory]
    [InlineData("fake", 3, true, TargetState.Unverified)]
    [InlineData("codex", 2, true, TargetState.Unverified)]
    [InlineData("codex", 3, false, TargetState.Unverified)]
    [InlineData("codex", 3, true, TargetState.Met)]
    public void Should_Leave_A_Target_Unverified_When_The_Basis_Is_Missing(string provider, int repetitions, bool complete, TargetState expected)
    {
        Claim[] all = [Claim(Rule, Lost.Places[0]), Claim(Contract.Rule, [.. Contract.Places])];

        var score = Score(provider, [.. Enumerable.Range(1, repetitions).Select(number => Observe(number, all) with { Status = complete ? RunStatus.Succeeded : RunStatus.Partial })]);

        Assert.Equal((expected, expected), (score.Targets.Precision, score.Targets.Recall));
        Assert.Equal(expected == TargetState.Unverified, score.Targets.WhyUnverified is not null);
    }

    [Fact]
    public void Should_Say_That_A_Target_Is_Not_Met_When_A_Model_Misses_Too_Much()
    {
        var score = Score("codex", [.. Enumerable.Range(1, 3).Select(static number => Observe(number, [Claim(Rule, Lost.Places[0])]))]);

        Assert.Equal((TargetState.Met, TargetState.NotMet), (score.Targets.Precision, score.Targets.Recall));
    }

    [Fact]
    public void Should_Hide_The_Author_And_Use_The_Judgement_When_A_Person_Reviews()
    {
        var results = Results([Observe(1, [Claim(Rule, Lost.Places[0]), Claim(Rule, new Place("api", "New.cs", 1, 1))])]);

        var item = Assert.Single(ReviewItem.Create(results, []));
        var judged = item with { Judgement = Judgement.Defect };

        Assert.Equal("New.cs", Assert.Single(item.Places).Path);
        Assert.DoesNotContain(typeof(ReviewItem).GetProperties(), static property => property.Name is "Configuration" or "Status" or "Count");
        Assert.Equal(new Share(1, 2), Assert.Single(Scoring.Score(results, [item])).Report.Precision);
        Assert.Equal(new Share(2, 2), Assert.Single(Scoring.Score(results, [judged])).Report.Precision);
        // It was not known before, so it does not say how much is found.
        Assert.Equal(new Share(1, 2), Assert.Single(Scoring.Score(results, [judged])).Report.Recall);
        Assert.Equal(Judgement.Defect, Assert.Single(ReviewItem.Create(results, [judged])).Judgement);
    }

    [Fact]
    public void Should_Print_The_Denominators_And_The_Missing_Basis_When_The_Report_Is_Written()
    {
        var results = Results([Observe(1, [Claim(Rule, Lost.Places[0])]) with { Violations = ["Something was changed."] }]);

        var text = ScoreReport.Write(results, Scoring.Score(results, []));

        Assert.Contains("| Recall | 50.0 % (1/2) | 50.0 % (1/2) |", text, StringComparison.Ordinal);
        Assert.Contains("**unverified.** No model was used", text, StringComparison.Ordinal);
        Assert.Contains("- shop, repetition 1: Something was changed.", text, StringComparison.Ordinal);
    }

    private static ConfigurationScore Score(params Observation[] observations) => Score("fake", observations);

    private static ConfigurationScore Score(string provider, Observation[] observations) => Assert.Single(Scoring.Score(Results(observations, provider), []));

    private static EvaluationResults Results(Observation[] observations, string provider = "fake") => new()
    {
        SchemaVersion = 1,
        ProductVersion = "test",
        StartedAt = DateTimeOffset.UnixEpoch,
        Repetitions = observations.Length,
        Limits = new LimitSettings(),
        Configurations = [new Configuration { Name = "one", Discovery = new AgentChoice { Provider = provider } }],
        Scenarios = [Shop],
        Observations = observations,
        Stopped = null,
    };

    private static Observation Observe(int repetition, IReadOnlyList<Claim> claims) => new()
    {
        Configuration = "one",
        Scenario = Shop.Name,
        Repetition = repetition,
        Status = RunStatus.Succeeded,
        Reason = null,
        Candidates = claims,
        Findings = claims,
        Units = new UnitCounts(0, 1, 0, 0, 0),
        Calls = 1,
        Tokens = null,
        CountedTokens = 0,
        Seconds = 1,
        Violations = [],
    };

    private static Claim Claim(string rule, params Place[] places) => new()
    {
        Id = Levante.AuditMesh.Evaluation.Claim.CreateId(Shop.Name, rule, "Title", "Cause", places),
        Fingerprint = rule + places[0].Path,
        Rule = rule,
        Title = "Title",
        RootCause = "Cause",
        Trigger = "Trigger",
        Status = CandidateStatus.Confirmed,
        Places = places,
    };
}
