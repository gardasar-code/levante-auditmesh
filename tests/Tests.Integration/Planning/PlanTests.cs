using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Contracts;
using Levante.AuditMesh.Infrastructure.Semantics;
using Levante.AuditMesh.Infrastructure.Sources;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Levante.AuditMesh.Tests.Integration.Planning;

/// <summary>Real commits of the synthetic repositories and a real database.</summary>
public sealed class PlanTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly TemporaryDirectory _temporary = new();
    private ServiceProvider _services = null!;
    private AsyncServiceScope _scope;
    private GitSourceStore _sources = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IRunStore Runs => _scope.ServiceProvider.GetRequiredService<IRunStore>();

    private IPlanStore Plans => _scope.ServiceProvider.GetRequiredService<IPlanStore>();

    public async ValueTask InitializeAsync()
    {
        await SyntheticRepository.CreateAsync("orders-api", _temporary.Combine("orders-api"), Ct);
        await SyntheticRepository.CreateAsync("orders-web", _temporary.Combine("orders-web"), Ct);
        _sources = new GitSourceStore(new SourceOptions { CacheDirectory = _temporary.Combine("cache"), LocalRoots = [_temporary.Path] });
        _services = PostgresFixture.CreateServices(await postgres.CreateMigratedAsync(Ct));
        _scope = _services.CreateAsyncScope();
        await _scope.ServiceProvider.GetRequiredService<ISettingsStore>().ApplyAsync(Settings(), Ct);
    }

    [Fact]
    public async Task Should_Give_The_Same_Plan_When_The_Same_Commits_Are_Planned_Twice()
    {
        var (first, inventory) = await PlanAsync("one", RunMode.Full);
        var (second, repeated) = await PlanAsync("two", RunMode.Full);

        Assert.Equal(inventory, repeated);
        Assert.Equal(await DescribeAsync(first), await DescribeAsync(second));

        using var result = JsonDocument.Parse(inventory);
        var api = result.RootElement.GetProperty("repositories")[0];
        Assert.Equal(["aspnetcore", "csharp", "dotnet"], api.GetProperty("technologies").EnumerateArray().Select(static item => item.GetString()));
        Assert.Equal(["npm", "typescript"], result.RootElement.GetProperty("repositories")[1].GetProperty("technologies").EnumerateArray().Select(static item => item.GetString()));
        var units = await Plans.ListUnitsAsync(first, Ct);
        Assert.Contains(units, static unit => unit.Key == "orders-api/src/Orders.Api#CSharp1/reliability" && unit.Files.Contains("src/Orders.Api/StockCounter.cs"));
        Assert.Contains(await Plans.ListGapsAsync(first, Ct), static gap => gap.Reason.StartsWith("Not source", StringComparison.Ordinal) && gap.Examples.Contains("README.md"));
    }

    [Fact]
    public async Task Should_Plan_Only_Unfinished_And_Changed_Work_When_The_Run_Is_Incremental()
    {
        var (first, _) = await PlanAsync("one", RunMode.Full);
        var units = await Plans.ListUnitsAsync(first, Ct);
        foreach (var unit in units.Skip(1))
        {
            await Plans.SetUnitStatusAsync(first, unit.Key, UnitStatus.Checked, null, Ct);
        }

        await Plans.SetUnitStatusAsync(first, units[0].Key, UnitStatus.Failed, "No answer.", Ct);
        await FinishAsync(first);

        var (second, _) = await PlanAsync("two", RunMode.Incremental);
        Assert.Equal([units[0].Key], await PlannedAsync(second));

        await Plans.SetUnitStatusAsync(second, units[0].Key, UnitStatus.Checked, null, Ct);
        await FinishAsync(second);
        await File.WriteAllTextAsync(_temporary.Combine("orders-web", "src", "search", "orderSearch.ts"), "export const changed = 1;\n", Ct);
        await SyntheticRepository.GitAsync(_temporary.Combine("orders-web"), Ct, "commit", "--quiet", "--no-gpg-sign", "-am", "change");

        var (third, _) = await PlanAsync("three", RunMode.Incremental);
        Assert.Equal(["orders-web/.#TypeScript1/correctness", "orders-web/.#TypeScript1/reliability", "orders-web/.#TypeScript1/security"], await PlannedAsync(third));
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
        _temporary.Dispose();
    }

    private WorkspaceSettings Settings() => new()
    {
        Id = TestData.Shop,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories = [.. ((string[])["orders-api", "orders-web"]).Select(name => new RepositorySettings
        {
            Id = RepositoryId.Parse(name),
            Source = new SourceSettings { Kind = SourceKind.Local, Path = _temporary.Combine(name) },
            Branch = SyntheticRepository.Branch,
            Profiles = AuditProfiles.All,
            Exclude = [],
            Tags = [],
        })],
        Groups = [],
        Relationships = [],
        Schedules = [],
    };

    private async Task<(Guid Run, string Inventory)> PlanAsync(string key, RunMode mode)
    {
        var settings = Settings();
        var run = TestData.Run(key) with
        {
            Mode = mode,
            Configuration = settings.ToJson(),
            Status = RunStatus.Running,
            Repositories = [.. settings.Repositories.Select(static item => item.Id)],
            CreatedAt = TestData.Now.AddHours(key.Length),
        };
        await Runs.AddAsync(run, Ct);
        await DoAsync(new AcquireHandler(_sources, Runs), RunStage.Acquire, run);
        var artifacts = _scope.ServiceProvider.GetRequiredService<IArtifactStore>();
        var files = Substitute.For<IArtifactFiles>();
        var storage = new ArtifactService(files, artifacts, new RetentionOptions(), TimeProvider.System);
        var typeScript = Substitute.For<ICodeAnalyzer>();
        typeScript.Language.Returns(SourceLanguage.TypeScript);
        typeScript.DescribeAsync(Ct).ReturnsForAnyArgs((null, "Not here."));
        var collector = new ContextCollector(Substitute.For<IContextGateway>(), Substitute.For<ISettingsStore>(), Substitute.For<IConnectionStore>(), storage, TimeProvider.System);
        var facts = _scope.ServiceProvider.GetRequiredService<ICodeFactsStore>();
        var indexer = new CodeIndexer(_sources, facts, files, storage, [new CSharpAnalyzer(), typeScript], new SemanticOptions(), TimeProvider.System);
        var alerts = _scope.ServiceProvider.GetRequiredService<IAlertStore>();
        var outcome = await DoAsync(
            new PlanHandler(_sources, Runs, Plans, _scope.ServiceProvider.GetRequiredService<IFindingStore>(), collector, indexer, facts, new AlertSelector(_sources, alerts, files, storage), alerts, artifacts, new YamlDocuments(), new AgentOptions()),
            RunStage.Plan, run);
        Assert.Equal((await PlannedAsync(run.Id)).Order(), outcome.Next!.Select(static task => task.Key).Order());
        return (run.Id, outcome.Result);
    }

    private static async Task<TaskOutcome.Completed> DoAsync(IStageHandler handler, RunStage stage, AuditRun run)
    {
        var task = new AuditTask { Id = Guid.CreateVersion7(), RunId = run.Id, Stage = stage, Key = NewTask.Whole, AvailableAt = TestData.Now };
        var outcome = Assert.IsType<TaskOutcome.Completed>(await handler.ExecuteAsync(new ClaimedTask(task, run), Ct));
        await outcome.Commit!(Ct);
        return outcome;
    }

    private async Task FinishAsync(Guid run) =>
        await Runs.UpdateAsync((await Runs.FindAsync(TestData.Shop, run, Ct))!.ChangeStatus(RunStatus.Partial, null, TestData.Now), Ct);

    private async Task<IEnumerable<string>> PlannedAsync(Guid run) =>
        (await Plans.ListUnitsAsync(run, Ct)).Where(static unit => unit.Status == UnitStatus.Planned).Select(static unit => unit.Key);

    private async Task<string> DescribeAsync(Guid run) =>
        JsonSerializer.Serialize((await Plans.ListUnitsAsync(run, Ct)).Select(static unit => unit with { RunId = Guid.Empty }), AuditMeshJson.Options)
        + JsonSerializer.Serialize((await Plans.ListGapsAsync(run, Ct)).Select(static gap => gap with { RunId = Guid.Empty }), AuditMeshJson.Options);
}
