using System.Runtime.CompilerServices;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Agents;

public sealed class BudgetTests(PostgresFixture postgres)
{
    private static readonly AccessContext Operator = new()
    {
        Actor = "tester",
        Role = Role.Operator,
        Channel = AccessChannel.Rest,
        Grants = [new WorkspaceGrant { Workspace = TestData.Shop }],
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Never_Pass_A_Limit_When_Calls_Start_Together()
    {
        await using var pipeline = await CreateAsync(new ScriptedProvider());
        var run = await AddRunAsync(pipeline);
        var limits = new LimitSettings { MaxTokens = 450 };

        var refusals = await Task.WhenAll(Enumerable.Range(0, 12).Select(index => AdmitAsync(pipeline, Call(run, pipeline, $"u{index}"), limits, new ProviderLimits { MaxConcurrent = 64 })));

        Assert.Equal(4, refusals.Count(static item => item is null));
        Assert.All(refusals.OfType<TaskOutcome>(), static item => Assert.True(Assert.IsType<TaskOutcome.Failed>(item).OverBudget));
        Assert.Equal(400, (await pipeline.QueryAsync(static database => database.Executions, Ct)).Sum(static item => item.CountedTokens));
    }

    [Fact]
    public async Task Should_Free_The_Place_But_Not_The_Tokens_When_A_Worker_Disappears()
    {
        await using var pipeline = await CreateAsync(new ScriptedProvider());
        var run = await AddRunAsync(pipeline);
        var account = new ProviderLimits { MaxConcurrent = 1, MaxTokensPerDay = 250 };
        Assert.Null(await AdmitAsync(pipeline, Call(run, pipeline, "lost"), new LimitSettings(), account));

        Assert.IsType<TaskOutcome.Deferred>(await AdmitAsync(pipeline, Call(run, pipeline, "early"), new LimitSettings(), account));
        pipeline.Time.Advance(TimeSpan.FromMinutes(21));
        Assert.Null(await AdmitAsync(pipeline, Call(run, pipeline, "later"), new LimitSettings(), account));
        pipeline.Time.Advance(TimeSpan.FromMinutes(21));
        var refusal = await AdmitAsync(pipeline, Call(run, pipeline, "last"), new LimitSettings(), account);

        Assert.Equal(TestData.Now.Date.AddDays(1), Assert.IsType<TaskOutcome.Deferred>(refusal).Until.UtcDateTime);
    }

    [Theory]
    [InlineData(AgentFailureKind.Quota)]
    [InlineData(AgentFailureKind.RateLimit)]
    public async Task Should_Stop_All_Calls_And_Go_On_By_Itself_When_The_Provider_Asks_To_Wait(AgentFailureKind kind)
    {
        var provider = new ScriptedProvider { Failure = kind, RetryAt = TestData.Now.AddHours(3) };
        await using var pipeline = await CreateAsync(provider);

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Deferred, 1), (run.Status, provider.Calls));
        provider.Failure = null;
        pipeline.Time.Advance(TimeSpan.FromHours(3));
        run = await FinishAsync(pipeline, run);
        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Null(Assert.Single(await pipeline.DoAsync<IAgentCallStore, IReadOnlyList<ProviderState>>(static (store, ct) => store.ListStatesAsync(ct), Ct)).Reason);
        Assert.Null((await pipeline.QueryAsync(static database => database.Executions.Where(static row => row.Failure != null), Ct)).Single().InputTokens);
    }

    [Fact]
    public async Task Should_Wait_For_An_Operator_When_The_Account_Is_Not_Accepted()
    {
        var provider = new ScriptedProvider { Failure = AgentFailureKind.Authentication };
        await using var pipeline = await CreateAsync(provider);

        var run = await pipeline.RunAsync(Ct);
        Assert.Equal((RunStatus.Blocked, 1), (run.Status, provider.Calls));
        pipeline.Time.Advance(TimeSpan.FromDays(2));
        await pipeline.WorkAsync(Ct);
        Assert.Equal(1, provider.Calls);

        provider.Failure = null;
        await CommandAsync(pipeline, (commands, ct) => commands.ResumeAsync(Operator, new ResumeRun("again", TestData.Shop, run.Id), ct));
        Assert.Equal(RunStatus.Succeeded, (await FinishAsync(pipeline, run)).Status);
    }

    [Theory]
    [InlineData(AgentFailureKind.Timeout)]
    [InlineData(AgentFailureKind.Unavailable)]
    public async Task Should_Not_Lose_The_Run_When_The_Provider_Is_Down_For_A_While(AgentFailureKind kind)
    {
        var provider = new ScriptedProvider { Failure = kind };
        await using var pipeline = await CreateAsync(provider);

        var run = await pipeline.RunAsync(Ct);
        var calls = provider.Calls;
        await pipeline.WorkAsync(Ct);

        Assert.InRange(calls, 1, 5);
        Assert.Equal(calls, provider.Calls);
        provider.Failure = null;
        Assert.Equal(RunStatus.Succeeded, (await FinishAsync(pipeline, run)).Status);
    }

    [Fact]
    public async Task Should_Leave_The_Rest_For_The_Next_Run_When_The_Budget_Is_Used_Up()
    {
        var provider = new ScriptedProvider();
        await using var pipeline = await CreateAsync(provider, static settings => settings with { Limits = settings.Limits with { MaxCalls = 3 } });

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Partial, 2), (run.Status, provider.Calls));
        var units = await pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct);
        Assert.Equal(2, units.Count(static item => item.Status == UnitStatus.Checked));
        var left = units.Where(static item => item.Status == UnitStatus.Deferred).ToList();
        Assert.NotEmpty(left);
        Assert.All(left, static item => Assert.Equal("The budget of the run (limits.maxCalls, limits.maxTokens) is used up.", item.Reason));

        var next = await pipeline.RunAsync(Ct);
        var done = await pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == next.Id && row.Status == UnitStatus.Checked), Ct);
        Assert.All(done, item => Assert.Contains(left, unit => unit.Files.SequenceEqual(item.Files) && unit.Profile == item.Profile));
    }

    [Fact]
    public async Task Should_Ask_The_Chosen_Agent_When_The_Settings_Or_The_Request_Name_One()
    {
        var provider = new ScriptedProvider();
        await using var pipeline = await CreateAsync(provider, static settings => settings with
        {
            Model = "small",
            Agents = new AgentSettings { Alternatives = [new AgentChoice { Provider = "scripted", Model = "large" }], Verification = new AgentChoice { Provider = "scripted", Model = "judge" } },
        });
        await pipeline.RunAsync(Ct, repositories: "orders-worker");
        Assert.Equal(["small"], provider.Models.Distinct());

        provider.Models.Clear();
        var start = new StartRun
        {
            IdempotencyKey = "1",
            Workspace = TestData.Shop,
            Mode = RunMode.Full,
            Agent = new AgentChoice { Provider = "scripted", Model = "large" },
            MaxTokens = 2_000_000,
        };
        var reference = await CommandAsync(pipeline, (commands, ct) => commands.StartAsync(Operator, start, ct));
        await pipeline.WorkAsync(Ct);

        Assert.Equal(["large"], provider.Models.Distinct());
        var frozen = WorkspaceSettings.FromJson((await FindAsync(pipeline, reference.Id)).Configuration);
        Assert.Equal((2_000_000, "judge"), (frozen.Limits.MaxTokens, frozen.Agents.Verification!.Model));
        await Assert.ThrowsAsync<InvalidCommandException>(() => CommandAsync(
            pipeline, (commands, ct) => commands.StartAsync(Operator, start with { IdempotencyKey = "2", Agent = new AgentChoice { Provider = "scripted", Model = "secret" } }, ct)));
        await Assert.ThrowsAsync<InvalidCommandException>(() => CommandAsync(
            pipeline, (commands, ct) => commands.StartAsync(Operator, start with { IdempotencyKey = "3", MaxTokens = 3_000_001 }, ct)));
    }

    private Task<AuditPipeline> CreateAsync(ScriptedProvider provider, Func<WorkspaceSettings, WorkspaceSettings>? change = null) => AuditPipeline.CreateAsync(
        postgres,
        Ct,
        settings =>
        {
            settings = settings with { Provider = "scripted", Repositories = [.. settings.Repositories.Select(static item => item with { Profiles = ["reliability"] })] };
            return change?.Invoke(settings) ?? settings;
        },
        services => services.AddSingleton<IAgentProvider>(provider));

    private static async Task<AuditRun> AddRunAsync(AuditPipeline pipeline) =>
        (await pipeline.DoAsync<IRunStore, (AuditRun Run, bool)>(static (runs, ct) => runs.AddAsync(TestData.Run(), ct), Ct)).Run;

    private static Task<TaskOutcome?> AdmitAsync(AuditPipeline pipeline, AgentExecution call, LimitSettings run, ProviderLimits account) => pipeline.DoAsync<IAgentCallStore, TaskOutcome?>(
        (store, ct) => store.AdmitAsync(call, call.StartedAt.AddMinutes(-20), ledger => AgentBudget.Decide(ledger, call.Stage, call.CountedTokens, run, account, call.StartedAt), ct), Ct);

    /// <summary>Lets the pauses pass until the run has an end.</summary>
    private static async Task<AuditRun> FinishAsync(AuditPipeline pipeline, AuditRun run)
    {
        for (var step = 0; step < 60; step++)
        {
            await pipeline.WorkAsync(Ct);
            run = await FindAsync(pipeline, run.Id);
            if (run.Status is RunStatus.Succeeded or RunStatus.Partial or RunStatus.Failed)
            {
                break;
            }

            pipeline.Time.Advance(TimeSpan.FromMinutes(5));
        }

        return run;
    }

    private static async Task<AuditRun> FindAsync(AuditPipeline pipeline, Guid id) =>
        (await pipeline.DoAsync<IRunStore, AuditRun?>((runs, ct) => runs.FindAsync(TestData.Shop, id, ct), Ct))!;

    private static Task<RunReference> CommandAsync(AuditPipeline pipeline, Func<RunCommands, CancellationToken, Task<RunReference>> command) =>
        pipeline.DoAsync<IServiceProvider, RunReference>(
            (services, ct) => command(ActivatorUtilities.CreateInstance<RunCommands>(services, ActivatorUtilities.CreateInstance<CommandExecutor>(services)), ct), Ct);

    private static AgentExecution Call(AuditRun run, AuditPipeline pipeline, string key) => new()
    {
        Id = Guid.CreateVersion7(),
        RunId = run.Id,
        Stage = RunStage.Verify,
        TaskKey = key,
        Provider = "scripted",
        Prompt = "p",
        PromptVersion = 1,
        InstructionsHash = "h",
        EvidenceHash = "h",
        SchemaVersion = 1,
        StartedAt = pipeline.Time.GetUtcNow(),
        CountedTokens = 100,
    };

    private sealed class ScriptedProvider : IAgentProvider
    {
        public AgentFailureKind? Failure { get; set; }

        public DateTimeOffset? RetryAt { get; init; }

        public int Calls { get; private set; }

        public List<string?> Models { get; } = [];

        public string Id => "scripted";

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => Task.FromResult(new AgentCapabilities(null));

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Calls++;
            Models.Add(request.Model);
            await Task.Yield();
            if (Failure is { } failure)
            {
                yield return new AgentEvent.Failed(failure, RetryAt);
                yield break;
            }

            yield return new AgentEvent.Output("""{"schemaVersion":1,"candidates":[]}""");
            yield return new AgentEvent.Completed();
        }
    }
}
