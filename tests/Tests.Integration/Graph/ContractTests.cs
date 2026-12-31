using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Graph;

public sealed class ContractTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly RepositoryId Api = RepositoryId.Parse("orders-api");
    private static readonly RepositoryId Web = RepositoryId.Parse("orders-web");
    private static readonly RepositoryId Worker = RepositoryId.Parse("orders-worker");
    private AuditPipeline _pipeline = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _pipeline = await AuditPipeline.CreateAsync(
            postgres,
            Ct,
            static settings => settings with { Relationships = [new RelationshipSettings { Provider = Api, Consumer = Web, Type = ContractType.Http, Contract = "orders" }] },
            static services => services.AddScoped<GraphReader>());
        await MoveAsync("guest-orders", "baseline");
    }

    [Fact]
    public async Task Should_Confirm_The_Mismatch_And_Not_The_Pinned_Package_When_The_Contract_Changed()
    {
        var run = await _pipeline.RunAsync(Ct, RunMode.CrossRepository);

        var labels = FixtureLabels.Load();
        var expected = labels["contract-nullability"];
        var finding = Assert.Single(await FindingsAsync());
        Assert.Equal((expected.Rule, FindingStatus.Open), (finding.Rule, finding.Status));
        Assert.Contains(finding.Severity.ToString().ToLowerInvariant(), expected.Severity);
        Assert.Equal([Api, Web], finding.Repositories);
        var anchors = await AnchorsAsync(run, CandidateStatus.Confirmed);
        Assert.Equal(
            expected.Anchors.Select(anchor => (anchor.Repository, labels.Commits[anchor.Repository][expected.Snapshot[anchor.Repository]], anchor.Path, anchor.StartLine, anchor.Sha256)),
            anchors.Select(static anchor => (anchor.Repository.Value, anchor.Commit.Value, anchor.Path, anchor.StartLine, anchor.Sha256)));
        Assert.Contains(await AnchorsAsync(run, CandidateStatus.Refuted), static anchor => anchor.Path == "src/components/orderBadge.ts");

        var edges = await EdgesAsync(run);
        var package = edges.Single(static edge => edge.Consumer == Worker && edge.Provider == Api);
        Assert.Equal((VersionState.ConsumerOlder, "[1.4.0]", "2.0.0"), (package.Version, package.ConsumerVersion, package.ProviderVersion));
        Assert.Contains("only after an upgrade", package.Note);
        Assert.Equal(labels["contract-pinned-package"].Anchors[0].Path, package.ProviderPlaces[0].Path);
        Assert.Contains(edges, static edge => edge.Consumer is null && edge.Contract == "POST /api/stock/take");
        var unit = Assert.Single(await _pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct));
        Assert.Equal(("orders-web>orders-api/http/src/api/orders.ts/contracts", UnitStatus.Checked), (unit.Key, unit.Status));
        Assert.Contains("src/Orders.Contracts/OrderDto.cs", unit.RelatedFiles);
    }

    [Fact]
    public async Task Should_Check_The_Package_When_The_Consumer_Uses_The_Current_Version()
    {
        await MoveAsync("baseline", "baseline");

        var run = await _pipeline.RunAsync(Ct, RunMode.CrossRepository);

        Assert.Empty(await FindingsAsync());
        var unit = (await _pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct)).Single(static unit => unit.Repository == Worker);
        Assert.Equal(["src/Orders.Worker/Orders.Worker.csproj", "src/Orders.Worker/InvoicePrinter.cs"], unit.Files);
        Assert.Equal(["src/Orders.Contracts/Orders.Contracts.csproj", "src/Orders.Contracts/OrderDto.cs"], unit.RelatedFiles);
    }

    [Fact]
    public async Task Should_Resolve_The_Finding_When_The_Consumer_Is_Fixed()
    {
        await _pipeline.RunAsync(Ct, RunMode.CrossRepository);
        await MoveAsync("guest-orders", "guest-orders");

        await _pipeline.RunAsync(Ct, RunMode.CrossRepository, "orders-web");
        Assert.Equal(FindingStatus.Open, Assert.Single(await FindingsAsync()).Status);

        await _pipeline.RunAsync(Ct, RunMode.CrossRepository);
        Assert.Equal(FindingStatus.Resolved, Assert.Single(await FindingsAsync()).Status);
    }

    [Fact]
    public async Task Should_Hide_Other_Repositories_When_The_Caller_Is_Limited()
    {
        var run = await _pipeline.RunAsync(Ct, RunMode.CrossRepository);

        var all = await ReadAsync(null, Api);
        Assert.Contains(all.Edges, static edge => edge.Consumer == Web);
        // The worker is pinned to an older version, a change does not reach it.
        Assert.Equal([Web], all.Impact.Keys);

        var limited = await ReadAsync([Api, Worker], Api);
        Assert.Contains(limited.Edges, static edge => edge.Consumer == Worker);
        Assert.DoesNotContain("orders-web", JsonSerializer.Serialize(limited, AuditMeshJson.Options));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => ReadAsync([Api], Web));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => ReadAsync([RepositoryId.Parse("other")], null));

        Task<GraphView> ReadAsync(IReadOnlyList<RepositoryId>? repositories, RepositoryId? changed) => _pipeline.DoAsync<GraphReader, GraphView>(
            (reader, ct) => reader.ReadAsync(
                new AccessContext
                {
                    Actor = "reader",
                    Role = Role.Viewer,
                    Grants = [new WorkspaceGrant { Workspace = TestData.Shop, Repositories = repositories?.ToHashSet() }],
                    Channel = AccessChannel.Rest,
                },
                TestData.Shop, run.Id, changed, 2, ct),
            Ct);
    }

    public ValueTask DisposeAsync() => _pipeline.DisposeAsync();

    private async Task MoveAsync(string api, string web)
    {
        await _pipeline.MoveAsync("orders-api", api, Ct);
        await _pipeline.MoveAsync("orders-web", web, Ct);
    }

    private Task<List<Finding>> FindingsAsync() => _pipeline.QueryAsync(static database => database.Findings, Ct);

    private Task<List<GraphEdge>> EdgesAsync(AuditRun run) => _pipeline.QueryAsync(database => database.Edges.Where(row => row.RunId == run.Id), Ct);

    private async Task<List<EvidenceAnchor>> AnchorsAsync(AuditRun run, CandidateStatus status) =>
    [
        .. (await _pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id && row.Status == status), Ct))
            .SelectMany(static item => JsonSerializer.Deserialize<CandidateDetails>(item.Details, AuditMeshJson.Options)!.Anchors),
    ];
}
