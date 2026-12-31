using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Agents;

/// <summary>The way of a test through the run. The sandbox is a script here, the real one is in the tests of the executor.</summary>
public sealed class ReproductionTests(PostgresFixture postgres)
{
    private const string Report = """<testsuites><testcase name="shows the answer of a single request"/><testcase name="keeps the newer answer when an older one is late">{0}</testcase></testsuites>""";
    private const string Failure = """<failure message="token = 'synthetic-canary-9'"/>""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Add_The_Test_To_The_Finding_When_It_Shows_The_Defect()
    {
        var sandbox = new ScriptedSandbox(new TestRun.Finished("sha256:1", Report.Replace("{0}", Failure, StringComparison.Ordinal)));
        await using var pipeline = await CreateAsync(sandbox);

        var run = await pipeline.RunAsync(Ct, repositories: "orders-web");

        Assert.Equal(RunStatus.Succeeded, run.Status);
        var (candidate, test) = await FindAsync(pipeline, run);
        Assert.Equal((CandidateStatus.Confirmed, TestOutcome.Reproduced), (candidate.Status, test!.Outcome));
        // The whole commit and the test, which knows its own place.
        var files = Assert.Single(sandbox.Runs);
        Assert.Equal("tests/regression/OrderSearch.regression.test.ts", Encoding.UTF8.GetString(files["test.txt"].Span));
        Assert.Contains("repository/src/search/orderSearch.ts", files.Keys);
        Assert.Contains("'../../src/search/orderSearch.ts'", Encoding.UTF8.GetString(files["repository/tests/regression/OrderSearch.regression.test.ts"].Span));

        var content = await pipeline.DoAsync<ArtifactService, ArtifactContent>((service, ct) => service.ReadAsync(Access, TestData.Shop, test.Artifact!, ct), Ct);
        var evidence = JsonSerializer.Deserialize<TestEvidenceFile>(content.Bytes, AuditMeshJson.Options)!;
        Assert.Equal(("sha256:1", TestOutcome.Reproduced, 2), (evidence.Image, evidence.Outcome, evidence.Results.Count));
        Assert.DoesNotContain("synthetic-canary-9", Encoding.UTF8.GetString(content.Bytes), StringComparison.Ordinal);
        Assert.Contains(await pipeline.QueryAsync(static database => database.FindingOccurrences, Ct), item => item.Details.Contains(test.Artifact!, StringComparison.Ordinal));
        var reports = await pipeline.QueryAsync(database => database.Reports.Where(row => row.RunId == run.Id && row.Format == ReportFormat.Markdown), Ct);
        var markdown = await pipeline.DoAsync<ArtifactService, ArtifactContent>((service, ct) => service.ReadAsync(Access, TestData.Shop, reports[0].Sha256, ct), Ct);
        Assert.Contains($"**Regression test:** reproduced. The test of the defect fails, the control passes. `{test.Artifact}`", Encoding.UTF8.GetString(markdown.Bytes));
    }

    [Theory]
    [InlineData("passes", TestOutcome.NotReproduced)]
    [InlineData("no report", TestOutcome.Inconclusive)]
    [InlineData("too long", TestOutcome.Inconclusive)]
    [InlineData("always interrupted", TestOutcome.Inconclusive)]
    [InlineData("no recipe", TestOutcome.Inconclusive)]
    public async Task Should_Keep_The_Verdict_Of_The_Source_When_A_Test_Shows_Nothing(string scenario, TestOutcome expected)
    {
        var sandbox = scenario switch
        {
            "passes" => new ScriptedSandbox(new TestRun.Finished("sha256:1", Report.Replace("{0}", string.Empty, StringComparison.Ordinal))),
            "no report" => new ScriptedSandbox(new TestRun.Finished("sha256:1", "Build FAILED.")),
            "too long" => new ScriptedSandbox(new TestRun.Useless("The tests took too long.", "sha256:1")),
            "always interrupted" => new ScriptedSandbox(new TestRun.Interrupted("The sandbox disappeared.")),
            _ => new ScriptedSandbox() { Problem = "There is no executor for tests." },
        };
        await using var pipeline = await CreateAsync(sandbox);

        var run = await FinishAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-web"));

        Assert.Equal(RunStatus.Succeeded, run.Status);
        var (candidate, test) = await FindAsync(pipeline, run);
        Assert.Equal((CandidateStatus.Confirmed, expected), (candidate.Status, test!.Outcome));
        Assert.Equal(scenario switch { "no recipe" => 0, "always interrupted" => 3, _ => 1 }, sandbox.Runs.Count);
        // Without a sandbox nobody is asked to write a test.
        Assert.Equal(scenario == "no recipe" ? 0 : 1, (await pipeline.QueryAsync(database => database.Executions.Where(row => row.RunId == run.Id && row.Prompt == "regression-test"), Ct)).Count);
        Assert.Single(await pipeline.QueryAsync(static database => database.Findings, Ct), static item => item.Rule == "reliability.stale-response");
    }

    [Fact]
    public async Task Should_Wait_Without_Another_Question_When_All_Places_Are_Taken()
    {
        var sandbox = new ScriptedSandbox(new TestRun.Busy(), new TestRun.Finished("sha256:1", Report.Replace("{0}", Failure, StringComparison.Ordinal)));
        await using var pipeline = await CreateAsync(sandbox);

        var run = await pipeline.RunAsync(Ct, repositories: "orders-web");
        Assert.Equal((RunStatus.Deferred, "All places for tests are taken."), (run.Status, run.StatusReason));
        run = await FinishAsync(pipeline, run);

        Assert.Equal(TestOutcome.Reproduced, (await FindAsync(pipeline, run)).Test!.Outcome);
        Assert.Single(await pipeline.QueryAsync(database => database.Executions.Where(row => row.RunId == run.Id && row.Prompt == "regression-test"), Ct));
    }

    [Fact]
    public async Task Should_Not_Replace_A_File_When_The_Name_Of_The_Test_Is_Taken()
    {
        var sandbox = new ScriptedSandbox();
        await using var pipeline = await CreateAsync(sandbox);
        Directory.CreateDirectory(Path.Combine(pipeline.Repository("orders-web"), "tests/regression"));
        await pipeline.CommitAsync("orders-web", "tests/regression/OrderSearch.regression.test.ts", "// existing\n", Ct);

        var (_, test) = await FindAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-web"));

        Assert.Equal((TestOutcome.Inconclusive, "The repository already has a file with the name of the test."), (test!.Outcome, test.Reason));
        Assert.Empty(sandbox.Runs);
    }

    [Fact]
    public async Task Should_Not_Execute_Anything_When_The_Repository_Has_No_Recipe()
    {
        var sandbox = new ScriptedSandbox();
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct, configure: services => services.Replace(ServiceDescriptor.Singleton<ITestSandbox>(sandbox)));

        var (candidate, test) = await FindAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-web"));

        Assert.Equal((CandidateStatus.Confirmed, null), (candidate.Status, test));
        Assert.Equal((0, 0), (sandbox.Runs.Count, sandbox.Questions));
    }

    internal static WorkspaceSettings WithTests(WorkspaceSettings settings) => settings with
    {
        Repositories = [.. settings.Repositories.Select(static item => item.Id.Value == "orders-web"
            ? item with { Tests = new TestSettings { Recipe = "node-tests", Directory = "tests/regression", Framework = "node:test, TypeScript without a build" } }
            : item)],
    };

    internal static async Task<(Candidate Candidate, TestDetails? Test)> FindAsync(AuditPipeline pipeline, AuditRun run)
    {
        var candidate = Assert.Single(await pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id && row.Rule == "reliability.stale-response"), Ct));
        return (candidate, JsonSerializer.Deserialize<VerificationDetails>(candidate.Verification!, AuditMeshJson.Options)!.Test);
    }

    private static AccessContext Access => new() { Actor = "tester", Role = Role.Viewer, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

    private static async Task<AuditRun> FinishAsync(AuditPipeline pipeline, AuditRun run)
    {
        for (var attempt = 0; attempt < 5 && !run.Status.IsFinal(); attempt++)
        {
            pipeline.Time.Advance(TimeSpan.FromMinutes(15));
            await pipeline.WorkAsync(Ct);
            run = (await pipeline.QueryAsync(database => database.Runs.Where(row => row.Id == run.Id), Ct))[0];
        }

        return run;
    }

    private Task<AuditPipeline> CreateAsync(ITestSandbox sandbox) =>
        AuditPipeline.CreateAsync(postgres, Ct, WithTests, services => services.Replace(ServiceDescriptor.Singleton(sandbox)));

    /// <summary>The last answer is repeated.</summary>
    private sealed class ScriptedSandbox(params TestRun[] answers) : ITestSandbox
    {
        public string? Problem { get; init; }

        public int Questions { get; private set; }

        public List<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> Runs { get; } = [];

        public Task<string?> FindProblemAsync(string recipe, CancellationToken ct)
        {
            Questions++;
            return Task.FromResult(Problem);
        }

        public Task<TestRun> RunAsync(string recipe, IReadOnlyCollection<TestFile> files, CancellationToken ct)
        {
            Assert.Equal("node-tests", recipe);
            Runs.Add(files.ToDictionary(static file => file.Path, static file => file.Content));
            return Task.FromResult(answers[Math.Min(Runs.Count, answers.Length) - 1]);
        }
    }
}
