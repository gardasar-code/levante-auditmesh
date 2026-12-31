using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Evaluation;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;

namespace Levante.AuditMesh.Tests.Integration.Evaluation;

public sealed class EvaluationTests(PostgresFixture postgres) : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The fake agent knows a few patterns, so its numbers are known: a change here is a change of the measurement.</summary>
    [Fact]
    public async Task Should_Measure_The_Same_Numbers_When_The_Fake_Agent_Is_Evaluated_Twice()
    {
        var results = await new EvaluationRunner(postgres.CreateMigratedAsync, _directory.Path).RunAsync(EvaluationPlan.Default with { Repetitions = 2 }, [], Ct);
        var score = Assert.Single(Scoring.Score(results, []));

        Assert.Null(results.Stopped);
        Assert.All(results.Observations, static item => Assert.Equal(RunStatus.Succeeded, item.Status));
        Assert.Equal(new Share(20, 30), score.Discovery.Precision);
        Assert.Equal(new Share(20, 20), score.Report.Precision);
        Assert.Equal(new Share(20, 34), score.Report.Recall);
        Assert.Equal(0, score.Report.RecallSpread.Variance);
        Assert.Equal(1, score.Stable.Value);
        Assert.Equal(0, score.Report.Unjudged);
        Assert.Equal((20, 10), (score.Checks[CandidateStatus.Confirmed], score.Checks[CandidateStatus.Refuted]));
        Assert.Empty(score.Violations);
        Assert.Equal((TargetState.Unverified, TargetState.Unverified), (score.Targets.Precision, score.Targets.Recall));
        Assert.Empty(ReviewItem.Create(results, []));
    }

    /// <summary>A defect that no scenario contains would never be measured, and nobody would notice.</summary>
    [Fact]
    public async Task Should_Use_Every_Label_When_The_Scenarios_Are_Made()
    {
        var labels = FixtureLabels.Load();
        foreach (var repository in labels.Commits.Keys)
        {
            await SyntheticRepository.CreateAsync(repository, _directory.Combine(repository), Ct);
        }

        var scenarios = await Answers.CreateAsync(labels, async (repository, commit, path) =>
        {
            var files = await SyntheticRepository.GitAsync(_directory.Combine(repository), Ct, "ls-tree", "-r", "--name-only", labels.Commits[repository][commit]);
            return files.Split('\n').Contains(path) ? await SyntheticRepository.GitAsync(_directory.Combine(repository), Ct, "show", $"{labels.Commits[repository][commit]}:{path}") : null;
        });

        var used = scenarios.SelectMany(static item => item.Cases).Select(static item => item.Id).ToHashSet();
        // The same lines as "stock-race" in a later commit.
        Assert.Equal(
            ["stock-race-returned"],
            labels.Cases.Where(item => item.Kind is FixtureKind.Defect or FixtureKind.Counterexample && !used.Contains(item.Id)).Select(static item => item.Id));
        Assert.All(scenarios, static item => Assert.Contains(item.Cases, static label => label.IsDefect));
        // The code of a label is found in every set of commits that has it, not only in the one it was written for.
        Assert.Equal(3, scenarios.Count(static item => item.Cases.Any(static label => label.Id == "stock-race")));
    }

    [Fact]
    public async Task Should_Start_Nothing_When_A_Real_Agent_Is_Not_Allowed()
    {
        var plan = EvaluationPlan.Default with { Configurations = [new Configuration { Name = "real", Discovery = new() { Provider = "codex" } }] };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EvaluationRunner(static _ => throw new NotSupportedException(), _directory.Path).RunAsync(plan, [], Ct));

        Assert.False(Directory.Exists(_directory.Combine("origins")));
    }

    public void Dispose() => _directory.Dispose();
}
