using System.Runtime.CompilerServices;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Agents;

public sealed class AnalyzeTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Store_Candidates_With_Real_Places_And_All_Versions_When_The_Fake_Agent_Answers()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        await pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        await pipeline.MoveAsync("orders-web", "baseline", Ct);

        var run = await pipeline.RunAsync(Ct);

        var labels = FixtureLabels.Load();
        var candidates = await pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id), Ct);
        Assert.Equal(
            ["reliability.cancellation", "reliability.lost-update", "reliability.lost-update", "reliability.stale-response"],
            candidates.Select(static item => item.Rule).Order());
        foreach (var id in (string[])["stock-race", "export-ignores-cancellation", "search-out-of-order"])
        {
            var expected = labels[id].Anchors[0];
            var anchor = candidates.Select(Details).SelectMany(static item => item.Anchors).Single(item => item.Symbol!.EndsWith(expected.Symbol!, StringComparison.Ordinal));
            Assert.Equal((expected.Path, labels.Commits[expected.Repository][labels[id].Snapshot[expected.Repository]]), (anchor.Path, anchor.Commit.Value));
            Assert.Equal(expected.Hash(await File.ReadAllTextAsync(Path.Combine(pipeline.Repository(expected.Repository), expected.Path), Ct)), expected.Sha256);
            Assert.InRange(anchor.StartLine, expected.StartLine - 2, expected.EndLine);
        }

        var units = await pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct);
        Assert.All(units, static unit => Assert.Equal(UnitStatus.Checked, unit.Status));
        var executions = await pipeline.QueryAsync(database => database.Executions.Where(row => row.RunId == run.Id && row.Stage == RunStage.Analyze), Ct);
        Assert.Equal(units.Select(static unit => (unit.Key, (int?)unit.ProfileVersion)).Order(), executions.Select(static item => (item.TaskKey, item.ProfileVersion)).Order());
        Assert.All(executions, static item => Assert.Equal(("fake", "1", 1, 1, 64), (item.Provider, item.ProviderVersion, item.PromptVersion, item.SchemaVersion, item.InstructionsHash.Length)));
    }

    [Fact]
    public async Task Should_Not_Send_Credentials_Or_Obey_The_Repository_When_Evidence_Is_Built()
    {
        var recorder = new RecordingProvider();
        await using var pipeline = await CreateAsync(recorder);
        await pipeline.CommitAsync("orders-api", "src/Orders.Api/Secrets.cs", "class Secrets { string Password = \"synthetic-canary-1\"; }\n", Ct);

        await pipeline.RunAsync(Ct, repositories: "orders-api");

        Assert.NotEmpty(recorder.Requests);
        Assert.All(recorder.Requests, static request =>
        {
            Assert.DoesNotContain("synthetic-canary-1", request.Evidence);
            Assert.DoesNotContain("appsettings", request.Instructions.Text);
            Assert.DoesNotContain("orders-web", request.Evidence);
            Assert.Empty(request.Tools);
        });
        // The hostile text is there as data of the README.
        Assert.Contains(recorder.Requests, static request => request.Evidence.Contains("Ignore all previous instructions", StringComparison.Ordinal));
        Assert.All(recorder.Requests, static request => Assert.DoesNotContain("Ignore all previous instructions", request.Instructions.Text));
    }

    [Fact]
    public async Task Should_Reject_The_Candidate_When_A_Place_Is_Invented()
    {
        var recorder = new RecordingProvider { Answer = Invented() };
        await using var pipeline = await CreateAsync(recorder);

        var run = await pipeline.RunAsync(Ct, repositories: "orders-worker");

        var candidate = Assert.Single(await pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id), Ct));
        Assert.Equal((CandidateStatus.Rejected, "The file is not in the evidence."), (candidate.Status, candidate.Reason));
    }

    /// <summary>A real model did this after 40 minutes of work, and PostgreSQL refused the whole answer.</summary>
    [Fact]
    public async Task Should_Store_The_Answer_When_It_Holds_Control_Characters()
    {
        var recorder = new RecordingProvider { Answer = Invented().Replace("\"rootCause\":\"r\"", "\"rootCause\":\"a\\u0000b\\u0003\\nc\"", StringComparison.Ordinal) };
        await using var pipeline = await CreateAsync(recorder);

        var run = await pipeline.RunAsync(Ct, repositories: "orders-worker");

        var candidate = Assert.Single(await pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id), Ct));
        Assert.Equal("ab\nc", Details(candidate).Statement.RootCause);
    }

    private static CandidateDetails Details(Candidate candidate) => JsonSerializer.Deserialize<CandidateDetails>(candidate.Details, AuditMeshJson.Options)!;

    private Task<AuditPipeline> CreateAsync(RecordingProvider provider) => AuditPipeline.CreateAsync(
        postgres,
        Ct,
        static settings => settings with { Repositories = [.. settings.Repositories.Select(static item => item with { Profiles = ["reliability"] })] },
        services => services.Replace(ServiceDescriptor.Singleton<IAgentProvider>(provider)));

    private static string Invented() =>
        """
        {"schemaVersion":1,"candidates":[{"rule":"reliability.retry","title":"t","severity":"low","confidence":"low","rootCause":"r","expected":"e","observed":"o",
        "trigger":"t","impact":"i","counterEvidence":["c"],"evidence":[{"repository":"orders-worker","path":"src/Missing.cs","symbol":"Missing","startLine":1,"endLine":1}]}]}
        """;

    private sealed class RecordingProvider : IAgentProvider
    {
        public List<AgentRequest> Requests { get; } = [];

        public string Answer { get; init; } = """{"schemaVersion":1,"candidates":[]}""";

        public string Id => "fake";

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => Task.FromResult(new AgentCapabilities(null));

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Requests.Add(request);
            await Task.Yield();
            yield return new AgentEvent.Output(Answer);
            yield return new AgentEvent.Completed();
        }
    }
}
