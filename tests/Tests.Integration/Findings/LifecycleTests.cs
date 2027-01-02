using System.Runtime.CompilerServices;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Findings;

public sealed class LifecycleTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Counter = "src/Orders.Api/StockCounter.cs";
    private const string Exporter = "src/Orders.Api/OrderExporter.cs";

    private readonly SwitchedAgent _agent = new();
    private AuditPipeline _pipeline = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _pipeline = await AuditPipeline.CreateAsync(postgres, Ct, configure: services => services
            .AddScoped<CommandExecutor>().AddScoped<FindingCommands>().Replace(ServiceDescriptor.Singleton<IAgentProvider>(_agent)));
        await _pipeline.MoveAsync("orders-api", "guest-orders", Ct);
    }

    [Fact]
    public async Task Should_Keep_One_Finding_When_The_Scan_Repeats_And_Lines_Move()
    {
        await RunAsync();
        var first = await RaceAsync();
        var line = (await DetailsAsync()).Anchors[0].StartLine;
        await RunAsync();
        await _pipeline.CommitAsync("orders-api", Counter, "// A new first line.\n\n" + await ReadAsync(Counter), Ct);
        await RunAsync(RunMode.Incremental);

        var last = await RaceAsync();
        Assert.Equal((first.Id, FindingStatus.Open, 1L), (last.Id, last.Status, last.Version));
        Assert.True(last.LastVerifiedAt > first.LastVerifiedAt);
        Assert.Equal(3, (await _pipeline.QueryAsync(database => database.FindingOccurrences.Where(row => row.FindingId == first.Id), Ct)).Count);
        Assert.Equal(2, (await FindingsAsync()).Count);
        Assert.Equal(line + 2, (await DetailsAsync()).Anchors[0].StartLine);

        Task<OccurrenceDetails> DetailsAsync() => _pipeline.DoAsync<IFindingStore, OccurrenceDetails>((store, ct) => store.GetLastDetailsAsync(first.Id, ct), Ct);
    }

    [Fact]
    public async Task Should_Resolve_And_Regress_Only_With_Evidence_When_The_Code_Changes()
    {
        await RunAsync();
        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);
        await RunAsync(RunMode.Incremental);
        Assert.Equal(FindingStatus.Resolved, (await RaceAsync()).Status);
        Assert.Equal(FindingStatus.Open, (await FindingsAsync()).Single(static item => item.Rule == "reliability.cancellation").Status);

        await _pipeline.MoveAsync("orders-api", "stock-regression", Ct);
        await RunAsync(RunMode.Incremental);

        var finding = await RaceAsync();
        Assert.Equal((FindingStatus.Regressed, 3L), (finding.Status, finding.Version));
        var events = await EventsAsync(finding);
        Assert.Equal([FindingStatus.Open, FindingStatus.Resolved, FindingStatus.Regressed], events.Select(static item => item.Status));
        Assert.All(events, static item => Assert.Equal(("auditmesh", true), (item.Actor, item.RunId is not null)));
        Assert.Contains("contradicts", events[1].Reason);
        Assert.Equal([null, Resolution.CodeChanged, null], events.Select(static item => item.Resolution));
        Assert.Null(finding.Resolution);
    }

    [Fact]
    public async Task Should_Not_Speak_Of_A_Repair_When_The_Same_Code_Is_Refuted()
    {
        await RunAsync();
        // Another file changes, so the commit is a new one. The code of the finding is not.
        await _pipeline.CommitAsync("orders-api", "note.md", "Nothing of it is code.", Ct);
        _agent.Mode = "refuted";
        await RunAsync();

        var finding = await RaceAsync();
        Assert.Equal((FindingStatus.Resolved, Resolution.SameCode), (finding.Status, finding.Resolution));
        Assert.StartsWith("The code is the same", (await EventsAsync(finding))[^1].Reason);

        await TriageAsync(finding, FindingStatus.Open, finding.Version, "I do not believe it.");
        Assert.Null((await RaceAsync()).Resolution);
    }

    [Fact]
    public async Task Should_Say_How_The_Last_Check_Ended_Until_A_Later_One_Confirms_It()
    {
        await RunAsync();
        var finding = await RaceAsync();
        Assert.Null(await LastAsync());

        _agent.Mode = "undecided";
        await RunAsync();
        var last = await LastAsync();
        Assert.Equal(CandidateStatus.Inconclusive, last?.Check.Status);
        Assert.Equal("The check named no place that contradicts the statement.", last?.Check.Reason);

        _agent.Mode = null;
        await RunAsync();
        Assert.Equal(CandidateStatus.Confirmed, (await LastAsync())?.Check.Status);

        Task<(Candidate Check, DateTimeOffset At)?> LastAsync() =>
            _pipeline.DoAsync<IFindingStore, (Candidate Check, DateTimeOffset At)?>((store, ct) => store.FindLastCheckAsync(finding.Id, ct), Ct);
    }

    [Theory]
    [InlineData("silent")]
    [InlineData("undecided")]
    [InlineData("failed")]
    public async Task Should_Stay_Open_When_The_Defect_Is_Only_Not_Mentioned(string mode)
    {
        await RunAsync();
        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);
        _agent.Mode = mode;

        await RunAsync(RunMode.Incremental);

        var finding = await RaceAsync();
        Assert.Equal((FindingStatus.Open, 1L), (finding.Status, finding.Version));
        Assert.Equal(finding.FirstObservedAt, finding.LastVerifiedAt);
    }

    [Fact]
    public async Task Should_Look_Again_When_An_Audit_Of_The_Links_Ran_After_The_Fix()
    {
        await RunAsync();
        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);
        await RunAsync(RunMode.CrossRepository);
        await RunAsync(RunMode.Incremental);

        Assert.Equal(FindingStatus.Resolved, (await RaceAsync()).Status);
    }

    [Fact]
    public async Task Should_Name_Known_Findings_That_Did_Not_Fit_And_Take_Them_Next_Time()
    {
        await RunAsync();
        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);
        // The code of both findings changed, and one check fits.
        await _pipeline.CommitAsync("orders-api", Exporter, "// Moved.\n" + await ReadAsync(Exporter), Ct);

        await LimitAsync(1);
        var run = await _pipeline.RunAsync(Ct, RunMode.Incremental, "orders-api");
        await LimitAsync(60);

        Assert.Equal(RunStatus.Partial, run.Status);
        Assert.Contains("Known findings not checked again", run.StatusReason);
        var gap = Assert.Single(await _pipeline.QueryAsync(database => database.Gaps.Where(row => row.RunId == run.Id && row.Kind == GapKind.NotRechecked), Ct));
        Assert.Equal(1, gap.Files);

        await RunAsync(RunMode.Incremental);
        await RunAsync(RunMode.Incremental);
        Assert.Equal(FindingStatus.Resolved, (await RaceAsync()).Status);
        Assert.All(await FindingsAsync(), finding => Assert.True(finding.LastVerifiedAt > finding.FirstObservedAt));
    }

    [Fact]
    public async Task Should_Analyze_Again_When_The_Checks_Of_The_Earlier_Run_Gave_No_Answer()
    {
        _agent.Mode = "unchecked";
        var partial = await _pipeline.RunAsync(Ct, RunMode.Full, "orders-api");
        Assert.Equal(RunStatus.Partial, partial.Status);
        Assert.Empty(await FindingsAsync());

        _agent.Mode = null;
        await RunAsync(RunMode.Incremental);

        Assert.Equal(2, (await FindingsAsync()).Count);
    }

    [Fact]
    public async Task Should_Analyze_Again_When_The_Earlier_Run_Was_Stopped()
    {
        await RunAsync();
        await _pipeline.CommitAsync("orders-api", Counter, "// A new first line.\n" + await ReadAsync(Counter), Ct);
        var stopped = await _pipeline.RunAsync(Ct, RunMode.Incremental, "orders-api");
        await _pipeline.DoAsync<AuditMeshDbContext, int>((database, ct) => database.Runs.Where(row => row.Id == stopped.Id)
            .ExecuteUpdateAsync(static set => set.SetProperty(static row => row.Status, RunStatus.Cancelled), ct), Ct);

        var next = await _pipeline.RunAsync(Ct, RunMode.Incremental, "orders-api");

        var units = await _pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == next.Id), Ct);
        Assert.All(units.Where(static unit => unit.Files.Contains(Counter)), static unit => Assert.Equal(UnitStatus.Checked, unit.Status));
        Assert.Contains(units, static unit => unit.Files.Contains(Counter));
    }

    [Fact]
    public async Task Should_Resolve_A_Removed_File_Only_When_The_Rest_Was_Checked()
    {
        await RunAsync();
        var file = Path.Combine(_pipeline.Repository("orders-api"), Counter);
        File.Delete(file);
        await _pipeline.CommitAsync("orders-api", "note.md", "removed", Ct);

        _agent.Mode = "failed";
        await RunAsync();
        Assert.Equal(FindingStatus.Open, (await RaceAsync()).Status);

        _agent.Mode = null;
        await RunAsync();
        Assert.Equal(FindingStatus.Resolved, (await RaceAsync()).Status);
        Assert.Contains("does not exist any more", (await EventsAsync(await RaceAsync()))[^1].Reason);
        Assert.Equal(Resolution.CodeGone, (await RaceAsync()).Resolution);
    }

    [Fact]
    public async Task Should_Keep_The_Finding_When_The_Type_Is_Renamed()
    {
        await RunAsync();
        var first = await RaceAsync();
        var text = await ReadAsync(Counter);
        File.Delete(Path.Combine(_pipeline.Repository("orders-api"), Counter));
        await _pipeline.CommitAsync("orders-api", "src/Orders.Api/ItemCounter.cs", text.Replace("StockCounter", "ItemCounter", StringComparison.Ordinal), Ct);

        await RunAsync(RunMode.Incremental);
        await RunAsync();

        Assert.Equal((first.Id, FindingStatus.Open), ((await RaceAsync()).Id, (await RaceAsync()).Status));
        Assert.Single(await _pipeline.QueryAsync(static database => database.FindingAliases, Ct));
    }

    [Fact]
    public async Task Should_Keep_The_Decision_And_Its_History_When_A_Person_Triages()
    {
        await RunAsync();
        var finding = await RaceAsync();
        var until = _pipeline.Time.GetUtcNow().AddHours(3);

        await TriageAsync(finding, FindingStatus.AcceptedRisk, 1, "One shop only.", until);
        await RunAsync();
        Assert.Equal((FindingStatus.AcceptedRisk, 2L), ((await RaceAsync()).Status, (await RaceAsync()).Version));

        await Assert.ThrowsAsync<VersionConflictException>(() => TriageAsync(finding, FindingStatus.FalsePositive, 1, "Late."));
        await Assert.ThrowsAsync<InvalidCommandException>(() => TriageAsync(finding, FindingStatus.Resolved, 2, "I fixed it."));
        await Assert.ThrowsAsync<InvalidCommandException>(() => TriageAsync(finding, FindingStatus.Suppressed, 2, " "));
        await Assert.ThrowsAsync<InvalidCommandException>(() => TriageAsync(finding, FindingStatus.FalsePositive, 2, "Has no end.", until));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => TriageAsync(finding, FindingStatus.Open, 2, "Not mine.", repository: "orders-web"));
        await Assert.ThrowsAsync<AccessForbiddenException>(() => TriageAsync(finding, FindingStatus.Open, 2, "Not allowed.", role: Role.Viewer));

        _pipeline.Time.Advance(TimeSpan.FromHours(3));
        await RunAsync();
        var events = await EventsAsync(finding);
        Assert.Equal(
            [("auditmesh", FindingStatus.Open), ("reviewer", FindingStatus.AcceptedRisk), ("auditmesh", FindingStatus.Open)],
            events.Select(static item => (item.Actor, item.Status)));
        Assert.Equal(("One shop only.", until), (events[1].Reason, events[1].ExpiresAt));
    }

    public ValueTask DisposeAsync() => _pipeline.DisposeAsync();

    private async Task RunAsync(RunMode mode = RunMode.Full)
    {
        var run = await _pipeline.RunAsync(Ct, mode, "orders-api");
        Assert.True(run.Status is RunStatus.Succeeded || (_agent.Mode == "failed" && run.Status == RunStatus.Partial), $"{run.Status}: {run.StatusReason}");
    }

    private Task LimitAsync(int units) => _pipeline.DoAsync<ISettingsStore, bool>(
        async (store, ct) =>
        {
            var settings = (await store.FindAsync(TestData.Shop, ct))!;
            return await store.ApplyAsync(settings with { Limits = settings.Limits with { MaxUnits = units } }, ct);
        },
        Ct);

    private Task<List<Finding>> FindingsAsync() => _pipeline.QueryAsync(static database => database.Findings, Ct);

    private async Task<Finding> RaceAsync() => (await FindingsAsync()).Single(static item => item.Rule == "reliability.lost-update");

    private Task<IReadOnlyList<FindingEvent>> EventsAsync(Finding finding) =>
        _pipeline.DoAsync<IFindingStore, IReadOnlyList<FindingEvent>>((store, ct) => store.ListEventsAsync(finding.Id, ct), Ct);

    private Task<string> ReadAsync(string file) => File.ReadAllTextAsync(Path.Combine(_pipeline.Repository("orders-api"), file), Ct);

    private Task<FindingState> TriageAsync(
        Finding finding, FindingStatus status, long version, string reason, DateTimeOffset? until = null, Role role = Role.Reviewer, string repository = "orders-api") =>
        _pipeline.DoAsync<FindingCommands, FindingState>(
            (commands, ct) => commands.TriageAsync(
                new AccessContext
                {
                    Actor = "reviewer",
                    Role = role,
                    Channel = AccessChannel.Rest,
                    Grants = [new WorkspaceGrant { Workspace = TestData.Shop, Repositories = new HashSet<RepositoryId> { RepositoryId.Parse(repository) } }],
                },
                new TriageFinding(Guid.NewGuid().ToString(), TestData.Shop, finding.Id, status, reason, version, until),
                ct),
            Ct);

    /// <summary>The fake agent, which can stop finding or deciding anything.</summary>
    private sealed class SwitchedAgent : IAgentProvider
    {
        private readonly FakeAgentProvider _fake = new();

        public string? Mode { get; set; }

        public string Id => _fake.Id;

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => _fake.ProbeAsync(ct);

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            var check = request.Instructions.Prompt == PromptCatalog.Verifier;
            AgentEvent[]? events = Mode switch
            {
                "failed" => [new AgentEvent.Failed(AgentFailureKind.Refusal)],
                "unchecked" when check => [new AgentEvent.Failed(AgentFailureKind.Refusal)],
                "silent" when !check => [new AgentEvent.Output("""{"schemaVersion":1,"candidates":[]}"""), new AgentEvent.Completed()],
                "silent" or "undecided" when check =>
                [
                    new AgentEvent.Output("""{"schemaVersion":1,"verdict":"refuted","reasoning":"I see nothing.","severity":"low","confidence":"low"}"""),
                    new AgentEvent.Completed(),
                ],
                "refuted" when check =>
                [
                    new AgentEvent.Output($$"""{"schemaVersion":1,"verdict":"refuted","reasoning":"The callers take turns.","severity":"low","confidence":"high","contradictions":[{"repository":"orders-api","path":"{{Counter}}","startLine":1,"endLine":1}]}"""),
                    new AgentEvent.Completed(),
                ],
                _ => null,
            };
            await foreach (var item in events?.ToAsyncEnumerable() ?? _fake.ExecuteAsync(request, ct))
            {
                yield return item;
            }
        }
    }
}
