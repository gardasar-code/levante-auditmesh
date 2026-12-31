using System.Runtime.CompilerServices;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class AgentRunnerTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly List<AgentExecution> _executions = [];

    [Fact]
    public async Task Should_Record_Who_Answered_When_The_Call_Succeeds()
    {
        var (answer, failure) = await AskAsync(
            new AgentEvent.Started("1.2.3", "model-x"), new AgentEvent.UsageChanged(new AgentUsage(10, null, 1)), new AgentEvent.UsageChanged(new AgentUsage(20, 5, 2)),
            new AgentEvent.Output("""{"schemaVersion":1,"candidates":[]}"""), new AgentEvent.Completed());

        Assert.Null(failure);
        Assert.Empty(answer!.Candidates);
        var execution = Assert.Single(_executions);
        Assert.Equal(("1.2.3", "model-x", "reliability", 1, 3, 1), (
            execution.ProviderVersion, execution.Model, execution.Prompt, execution.PromptVersion, execution.ProfileVersion!.Value, execution.SchemaVersion));
        Assert.Equal((20L, 5L, 2L, null), (execution.InputTokens, execution.CachedInputTokens, execution.OutputTokens, execution.Failure));
    }

    [Theory]
    [InlineData(AgentFailureKind.Unavailable, typeof(TaskOutcome.Retry))]
    [InlineData(AgentFailureKind.NotIsolated, typeof(TaskOutcome.Blocked))]
    [InlineData(AgentFailureKind.Authentication, typeof(TaskOutcome.Blocked))]
    [InlineData(AgentFailureKind.Quota, typeof(TaskOutcome.Deferred))]
    [InlineData(AgentFailureKind.RateLimit, typeof(TaskOutcome.Deferred))]
    [InlineData(AgentFailureKind.Refusal, typeof(TaskOutcome.Failed))]
    [InlineData(AgentFailureKind.Timeout, typeof(TaskOutcome.Retry))]
    [InlineData(AgentFailureKind.Malformed, typeof(TaskOutcome.Retry))]
    public async Task Should_Choose_The_Reaction_When_A_Call_Fails(AgentFailureKind kind, Type expected)
    {
        var (answer, failure) = await AskAsync(new AgentEvent.Output("""{"schemaVersion":1,"candidates":[]}"""), new AgentEvent.Failed(kind));

        Assert.Null(answer);
        Assert.IsType(expected, failure);
        Assert.Equal(kind, Assert.Single(_executions).Failure);
        Assert.Null(_executions[0].Model);
    }

    [Fact]
    public async Task Should_Wait_Until_The_Named_Moment_When_The_Quota_Is_Used_Up()
    {
        var (_, failure) = await AskAsync(new AgentEvent.Failed(AgentFailureKind.Quota, Now.AddHours(3)));

        Assert.Equal(Now.AddHours(3), Assert.IsType<TaskOutcome.Deferred>(failure).Until);
    }

    [Fact]
    public async Task Should_Not_Accept_An_Answer_When_It_Is_Not_Finished_Or_Not_Valid()
    {
        AgentEvent output = new AgentEvent.Output("""{"schemaVersion":1,"candidates":[]}""");

        Assert.IsType<TaskOutcome.Retry>((await AskAsync(output)).Failure);
        Assert.IsType<TaskOutcome.Retry>((await AskAsync(new AgentEvent.Completed())).Failure);
        Assert.IsType<TaskOutcome.Retry>((await AskAsync(output, output, new AgentEvent.Completed())).Failure);
        Assert.IsType<TaskOutcome.Retry>((await AskAsync(new AgentEvent.Output("Looks good to me."), new AgentEvent.Completed())).Failure);
        Assert.Equal(
            [AgentFailureKind.Unavailable, AgentFailureKind.Malformed, AgentFailureKind.Malformed, AgentFailureKind.Malformed], _executions.Select(static item => item.Failure!.Value));
    }

    [Fact]
    public async Task Should_Block_When_The_Provider_Is_Not_Registered() =>
        Assert.IsType<TaskOutcome.Blocked>((await AskAsync("codex")).Failure);

    private Task<(CandidateBatch? Answer, TaskOutcome? Failure)> AskAsync(params AgentEvent[] events) => AskAsync("scripted", events);

    private Task<(CandidateBatch? Answer, TaskOutcome? Failure)> AskAsync(string provider, params AgentEvent[] events)
    {
        var run = new AuditRun
        {
            Id = Guid.CreateVersion7(),
            Workspace = WorkspaceId.Parse("shop"),
            Repositories = [],
            Mode = RunMode.Full,
            Trigger = RunTrigger.Manual,
            TriggerKey = "t",
            RequestedBy = "t",
            Configuration = "{}",
            ConfigurationHash = "h",
            CreatedAt = Now,
        };
        var task = new AuditTask { Id = Guid.CreateVersion7(), RunId = run.Id, Stage = RunStage.Analyze, Key = "u", AvailableAt = Now, Attempts = 1 };
        return new AgentRunner([new ScriptedProvider(events)], new Store(_executions), new FakeTimeProvider(Now)).AskAsync(
            new ClaimedTask(task, run), provider, PromptCatalog.Compose(PromptCatalog.Reliability), "{}", 1, 3,
            static json => AgentAnswer.ParseCandidates(json, AuditProfiles.Reliability), TestContext.Current.CancellationToken);
    }

    private sealed class ScriptedProvider(AgentEvent[] events) : IAgentProvider
    {
        public string Id => "scripted";

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => Task.FromResult(new AgentCapabilities(null, false, false));

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Assert.Empty(request.Tools);
            foreach (var item in events)
            {
                await Task.Yield();
                yield return item;
            }
        }
    }

    private sealed class Store(List<AgentExecution> executions) : IAgentExecutionStore
    {
        public Task AddAsync(AgentExecution execution, CancellationToken ct)
        {
            executions.Add(execution);
            return Task.CompletedTask;
        }
    }
}
