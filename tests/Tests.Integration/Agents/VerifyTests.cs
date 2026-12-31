using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Agents;

public sealed class VerifyTests(PostgresFixture postgres)
{
    private const string Counter = "src/Orders.Api/StockCounter.cs";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Confirm_The_Race_And_Refute_The_Locked_Version_When_Candidates_Are_Checked()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);

        var run = await pipeline.RunAsync(Ct, repositories: "orders-api");

        var candidates = await CandidatesAsync(pipeline, run);
        var race = candidates.Single(static item => item.Details.Contains("StockCounter.TryTake", StringComparison.Ordinal));
        Assert.Equal(CandidateStatus.Confirmed, race.Status);
        Assert.Contains("Orders.Api.StockCounter.TryTake", race.Details);
        var locked = candidates.Single(static item => item.Details.Contains("ReservationCounter.TryReserve", StringComparison.Ordinal));
        Assert.Equal((CandidateStatus.Refuted, "The place is protected against it."), (locked.Status, locked.Reason));
        Assert.NotEmpty(JsonSerializer.Deserialize<VerificationDetails>(locked.Verification!, AuditMeshJson.Options)!.Contradictions);
        // A separate session with its own prompt.
        Assert.Equal(candidates.Count, (await pipeline.QueryAsync(
            database => database.Executions.Where(row => row.RunId == run.Id && row.Prompt == "verifier" && row.Stage == RunStage.Verify), Ct)).Count);
    }

    [Fact]
    public async Task Should_Give_The_Same_Hash_When_The_Same_Evidence_Is_Checked_Again()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);

        var first = await CandidatesAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-api"));
        var second = await CandidatesAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-api"));

        Assert.NotEmpty(first);
        Assert.Equal(
            first.Select(static item => item.Artifact).Order(), second.Where(static item => item.FindingId is null).Select(static item => item.Artifact).Order());
    }

    [Fact]
    public async Task Should_Check_Rights_And_Content_When_An_Artifact_Is_Read()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        var run = await pipeline.RunAsync(Ct, repositories: "orders-api");
        var hash = (await CandidatesAsync(pipeline, run))[0].Artifact!;

        var content = await ReadAsync(Access("orders-api"));
        Assert.Contains("excerpt", Encoding.UTF8.GetString(content.Bytes));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => ReadAsync(Access("orders-web")));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => ReadAsync(Access() with { Grants = [new WorkspaceGrant { Workspace = WorkspaceId.Parse("other") }] }));

        var file = Assert.Single(Directory.EnumerateFiles(pipeline.Artifacts, hash, SearchOption.AllDirectories));
        await File.AppendAllTextAsync(file, "x", Ct);
        await Assert.ThrowsAsync<DamagedArtifactException>(() => ReadAsync(Access()));

        // The right is checked before the file: its absence is not noticed without it.
        File.Delete(file);
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => ReadAsync(Access("orders-web")));
        await Assert.ThrowsAsync<DamagedArtifactException>(() => ReadAsync(Access()));

        Task<ArtifactContent> ReadAsync(AccessContext access) =>
            pipeline.DoAsync<ArtifactService, ArtifactContent>((service, ct) => service.ReadAsync(access, TestData.Shop, hash, ct), Ct);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"verdict":"confirmed","reasoning":"Sure.","severity":"high","confidence":"high"}""", "no place that shows")]
    [InlineData("""{"schemaVersion":1,"verdict":"refuted","reasoning":"I doubt it.","severity":"low","confidence":"low"}""", "no place that contradicts")]
    [InlineData("""{"schemaVersion":1,"verdict":"confirmed","reasoning":"Sure.","severity":"high","confidence":"high","evidence":[{"repository":"orders-api","path":"src/Gone.cs","startLine":1,"endLine":1}]}""", "does not exist")]
    [InlineData("""{"schemaVersion":1,"verdict":"refuted","reasoning":"No.","severity":"low","confidence":"low","contradictions":[{"repository":"orders-api","path":"src/Orders.Api/StockCounter.cs","symbol":"StockCounter.Available","startLine":11,"endLine":18}]}""", "does not exist")]
    [InlineData("""{"schemaVersion":1,"verdict":"inconclusive","reasoning":"The callers are unknown.","severity":"low","confidence":"low","missing":["Callers"]}""", "callers are unknown")]
    public async Task Should_Stay_Inconclusive_When_The_Verdict_Has_No_Real_Place(string answer, string reason)
    {
        await using var pipeline = await CreateAsync(new ScriptedVerifier(new AgentEvent.Output(answer), new AgentEvent.Completed()));

        var candidate = Assert.Single(await CandidatesAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-api")), IsRace);

        Assert.Equal(CandidateStatus.Inconclusive, candidate.Status);
        Assert.Contains(reason, candidate.Reason);
    }

    [Fact]
    public async Task Should_Prove_Nothing_When_The_Check_Itself_Fails()
    {
        await using var pipeline = await CreateAsync(new ScriptedVerifier(new AgentEvent.Failed(AgentFailureKind.Refusal)));

        var candidate = Assert.Single(await CandidatesAsync(pipeline, await pipeline.RunAsync(Ct, repositories: "orders-api")), IsRace);

        Assert.Equal((CandidateStatus.Inconclusive, null, null), (candidate.Status, candidate.Verification, candidate.Artifact));
        Assert.DoesNotContain(await pipeline.QueryAsync(static database => database.Findings, Ct), static item => item.Rule == "reliability.lost-update");
    }

    private static bool IsRace(Candidate candidate) => candidate.Details.Contains(Counter, StringComparison.Ordinal);

    private static AccessContext Access(params string[] repositories) => new()
    {
        Actor = "tester",
        Role = Role.Viewer,
        Channel = AccessChannel.Rest,
        Grants = [new WorkspaceGrant { Workspace = TestData.Shop, Repositories = repositories.Length == 0 ? null : repositories.Select(RepositoryId.Parse).ToHashSet() }],
    };

    private static Task<List<Candidate>> CandidatesAsync(AuditPipeline pipeline, AuditRun run) =>
        pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id), Ct);

    private Task<AuditPipeline> CreateAsync(IAgentProvider provider) =>
        AuditPipeline.CreateAsync(postgres, Ct, configure: services => services.Replace(ServiceDescriptor.Singleton(provider)));

    /// <summary>The analysis of the fake agent with another check.</summary>
    private sealed class ScriptedVerifier(params AgentEvent[] events) : IAgentProvider
    {
        private readonly FakeAgentProvider _fake = new();

        public string Id => _fake.Id;

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => _fake.ProbeAsync(ct);

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            await foreach (var item in request.Instructions.Prompt == PromptCatalog.Verifier ? events.ToAsyncEnumerable() : _fake.ExecuteAsync(request, ct))
            {
                yield return item;
            }
        }
    }
}
