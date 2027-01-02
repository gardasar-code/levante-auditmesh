using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class AgentRunnerTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    private const string Secret = "synthetic-value-42";
    private const string Evidence = $$"""{"path":"orders.cs","text":"password = '{{Secret}}'"}""";
    private const string Empty = """{"schemaVersion":1,"candidates":[]}""";

    private static readonly WorkspaceSettings Settings = new()
    {
        Id = WorkspaceId.Parse("shop"),
        Provider = "scripted",
        Limits = new LimitSettings(),
        Repositories = [],
        Groups = [],
        Relationships = [],
        Schedules = [],
    };

    private readonly List<AgentExecution> _executions = [];
    private readonly Files _files = new();
    private RetentionOptions _retention = new() { ExchangeDays = 7 };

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
        Assert.Equal(("wanted", 22L, Now), (execution.RequestedModel, execution.CountedTokens, execution.FinishedAt));
    }

    [Theory]
    [InlineData(AgentFailureKind.Unavailable, typeof(TaskOutcome.Retry))]
    [InlineData(AgentFailureKind.NotIsolated, typeof(TaskOutcome.Blocked))]
    [InlineData(AgentFailureKind.Authentication, typeof(TaskOutcome.Blocked))]
    [InlineData(AgentFailureKind.Unsupported, typeof(TaskOutcome.Blocked))]
    [InlineData(AgentFailureKind.TooLong, typeof(TaskOutcome.Failed))]
    [InlineData(AgentFailureKind.Busy, typeof(TaskOutcome.Deferred))]
    [InlineData(AgentFailureKind.NoExecutor, typeof(TaskOutcome.Deferred))]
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
        Assert.Null(_executions[0].InputTokens);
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
    public async Task Should_Count_The_Call_When_The_Task_Is_Cancelled()
    {
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskAsync("scripted", cancelled.Token, new AgentEvent.Completed()));

        var execution = Assert.Single(_executions);
        Assert.Equal((AgentFailureKind.Cancelled, Now), (execution.Failure, execution.FinishedAt));
        Assert.True(execution.CountedTokens > 0);
    }

    [Fact]
    public async Task Should_Keep_The_Question_And_The_Answer_Without_Credentials_When_The_Installation_Wants_It()
    {
        await AskAsync(new AgentEvent.Output($"Use the password = \"{Secret}\""), new AgentEvent.Completed());

        var (artifact, content) = Assert.Single(_files.Saved);
        Assert.Equal((artifact.Sha256, AgentFailureKind.Malformed), (_executions[0].Exchange, _executions[0].Failure));
        Assert.Equal((Sensitivity.Exchange, Now.AddDays(7)), (artifact.Sensitivity, artifact.ExpiresAt));
        var exchange = JsonSerializer.Deserialize<AgentExchange>(content, AuditMeshJson.Options)!;
        Assert.Equal(_executions[0].Id, exchange.Call);
        Assert.Contains("orders", exchange.Evidence, StringComparison.Ordinal);
        Assert.StartsWith("Use the password", exchange.Answer, StringComparison.Ordinal);
        Assert.NotEmpty(exchange.Instructions);
        Assert.DoesNotContain(Secret, Encoding.UTF8.GetString(content), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Keep_Nothing_When_The_Installation_Has_Not_Asked_For_It()
    {
        _retention = new RetentionOptions();

        await AskAsync(new AgentEvent.Output(Empty), new AgentEvent.Completed());

        Assert.Empty(_files.Saved);
        Assert.Null(_executions[0].Exchange);
    }

    [Fact]
    public async Task Should_Keep_The_Question_Only_When_The_Agent_Got_It()
    {
        await AskAsync(new AgentEvent.Failed(AgentFailureKind.Refusal));
        await AskAsync(new AgentEvent.Failed(AgentFailureKind.Busy));

        Assert.Single(_files.Saved);
        Assert.Null(JsonSerializer.Deserialize<AgentExchange>(_files.Saved[0].Content, AuditMeshJson.Options)!.Answer);
        Assert.Equal([true, false], _executions.Select(static item => item.Exchange is not null));
    }

    [Fact]
    public async Task Should_Use_The_Answer_When_It_Cannot_Be_Kept()
    {
        _files.Broken = true;

        var (answer, failure) = await AskAsync(new AgentEvent.Output(Empty), new AgentEvent.Completed());

        Assert.NotNull(answer);
        Assert.Null(failure);
        Assert.Null(_executions[0].Exchange);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(-1, false)]
    public void Should_Limit_The_Days_When_Questions_And_Answers_Are_Kept(int days, bool valid) =>
        Assert.Equal(valid, !new RetentionOptions { ExchangeDays = days }.Validate().Any());

    [Fact]
    public async Task Should_Block_When_The_Provider_Is_Not_Registered() =>
        Assert.IsType<TaskOutcome.Blocked>((await AskAsync("codex")).Failure);

    private Task<(CandidateBatch? Answer, TaskOutcome? Failure)> AskAsync(params AgentEvent[] events) => AskAsync("scripted", events);

    private Task<(CandidateBatch? Answer, TaskOutcome? Failure)> AskAsync(string provider, params AgentEvent[] events) => AskAsync(provider, TestContext.Current.CancellationToken, events);

    private Task<(CandidateBatch? Answer, TaskOutcome? Failure)> AskAsync(string provider, CancellationToken ct, params AgentEvent[] events)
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
        var time = new FakeTimeProvider(Now);
        return new AgentRunner([new ScriptedProvider(events)], new Store(_executions), new ExchangeKeeper(new ArtifactService(_files, _files, _retention, time), _files, _retention), new AgentOptions(), time).AskAsync(
            new ClaimedTask(task, run), Settings, new AgentChoice { Provider = provider, Model = "wanted" }, PromptCatalog.Compose(PromptCatalog.Reliability), Evidence, 1, 3,
            static json => AgentAnswer.ParseCandidates(json, AuditProfiles.Reliability), ct);
    }

    private sealed class ScriptedProvider(AgentEvent[] events) : IAgentProvider
    {
        public string Id => "scripted";

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => Task.FromResult(new AgentCapabilities(null));

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Assert.Empty(request.Tools);
            Assert.Equal("wanted", request.Model);
            ct.ThrowIfCancellationRequested();
            foreach (var item in events)
            {
                await Task.Yield();
                yield return item;
            }
        }
    }

    private sealed class Files : IArtifactFiles, IArtifactStore
    {
        private readonly Dictionary<string, byte[]> _content = [];

        public List<(EvidenceArtifact Artifact, byte[] Content)> Saved { get; } = [];

        public bool Broken { get; set; }

        public Task WriteAsync(WorkspaceId workspace, string sha256, ReadOnlyMemory<byte> content, CancellationToken ct)
        {
            _content[sha256] = Broken ? throw new IOException("The disk is full.") : content.ToArray();
            return Task.CompletedTask;
        }

        public Task AddAsync(EvidenceArtifact artifact, CancellationToken ct)
        {
            Saved.Add((artifact, _content[artifact.Sha256]));
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReadAsync(WorkspaceId workspace, string sha256, CancellationToken ct) => throw new NotSupportedException();

        public Task<EvidenceArtifact?> FindAsync(WorkspaceId workspace, string sha256, CancellationToken ct) => throw new NotSupportedException();

        public bool Remove(WorkspaceId workspace, string sha256, DateTimeOffset writtenBefore) => throw new NotSupportedException();

        public long? MeasureFreeSpace() => null;
    }

    private sealed class Store(List<AgentExecution> executions) : IAgentCallStore
    {
        private ProviderState? _state;

        public Task<TaskOutcome?> AdmitAsync(AgentExecution execution, DateTimeOffset lostBefore, Func<AgentLedger, AgentAdmission> decide, CancellationToken ct)
        {
            var refusal = decide(new AgentLedger(_state, 0, 0, 0, 0, 0)).Refusal;
            if (refusal is null)
            {
                Assert.Null(execution.FinishedAt);
                Assert.True(execution.CountedTokens > 0);
                executions.Add(execution);
            }

            return Task.FromResult(refusal);
        }

        public Task FinishAsync(AgentExecution execution, Func<ProviderState?, ProviderState?> change, CancellationToken ct)
        {
            executions[executions.FindIndex(item => item.Id == execution.Id)] = execution;
            _state = change(_state);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ProviderState>> ListStatesAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ResetAsync(IReadOnlyCollection<string> providers, CancellationToken ct) => throw new NotSupportedException();
    }
}
