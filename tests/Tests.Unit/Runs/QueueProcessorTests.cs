using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Runs;

public sealed class QueueProcessorTests
{
    private static readonly QueueOptions Options = new() { Lease = TimeSpan.FromMilliseconds(600) };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Keep_The_Answer_When_One_Renewal_Fails()
    {
        var lease = new Lease(failures: 1);
        var queue = new Queue();

        Assert.IsType<TaskOutcome.Completed>(await ProcessAsync(queue, lease, TimeSpan.FromMilliseconds(900)));

        Assert.IsType<TaskOutcome.Completed>(Assert.Single(queue.Stored));
        Assert.True(lease.Calls > 1, "Nothing renewed the lease after the failure.");
    }

    [Fact]
    public async Task Should_Stop_The_Work_When_The_Lease_Ends_Without_A_Renewal()
    {
        var queue = new Queue();

        Assert.Null(await ProcessAsync(queue, new Lease(failures: int.MaxValue), TimeSpan.FromMinutes(1)));

        Assert.Empty(queue.Stored);
    }

    [Fact]
    public async Task Should_Store_The_Same_Answer_Again_When_The_Connection_Breaks()
    {
        var queue = new Queue(new InvalidOperationException("outer", new BrokenConnection()), times: 1);

        Assert.IsType<TaskOutcome.Completed>(await ProcessAsync(queue, new Lease(), TimeSpan.Zero));
    }

    [Fact]
    public async Task Should_Say_Why_When_The_Result_Cannot_Be_Stored()
    {
        var queue = new Queue(new ArgumentException("private text"), times: int.MaxValue);

        var retry = Assert.IsType<TaskOutcome.Retry>(await ProcessAsync(queue, new Lease(), TimeSpan.Zero));

        Assert.Equal("The result could not be stored: ArgumentException.", retry.Error);
        Assert.Same(retry, Assert.Single(queue.Stored));
    }

    private static async Task<TaskOutcome?> ProcessAsync(Queue queue, Lease lease, TimeSpan work) =>
        (await new QueueProcessor(queue, lease, [new Handler(work)], Options).ProcessNextAsync("test", Ct))!.Value.Outcome;

    /// <summary>One task. A completed result cannot be stored the given number of times.</summary>
    private sealed class Queue(Exception? problem = null, int times = 0) : ITaskQueue
    {
        private int _left = times;

        public List<TaskOutcome> Stored { get; } = [];

        public Task<ClaimedTask?> ClaimAsync(string worker, TimeSpan lease, ClaimLimits limits, CancellationToken ct)
        {
            var run = new AuditRun
            {
                Id = Guid.CreateVersion7(),
                Workspace = WorkspaceId.Parse("shop"),
                Repositories = [],
                Mode = RunMode.Full,
                Trigger = RunTrigger.Manual,
                TriggerKey = "one",
                RequestedBy = "test",
                Configuration = "{}",
                ConfigurationHash = "x",
                CreatedAt = DateTimeOffset.UnixEpoch,
            };
            var task = new AuditTask { Id = Guid.CreateVersion7(), RunId = run.Id, Stage = RunStage.Analyze, Key = "a", Input = "{}", Attempts = 1, AvailableAt = DateTimeOffset.UnixEpoch };
            return Task.FromResult<ClaimedTask?>(new ClaimedTask(task, run));
        }

        public Task<bool> FinishAsync(AuditTask task, TaskOutcome outcome, CancellationToken ct)
        {
            if (outcome is TaskOutcome.Completed && _left-- > 0)
            {
                throw problem!;
            }

            Stored.Add(outcome);
            return Task.FromResult(true);
        }

        public Task AddAsync(Guid runId, IReadOnlyList<NewTask> tasks, CancellationToken ct) => throw new NotSupportedException();

        public Task<AuditRun> CancelRunAsync(Guid runId, string actor, CancellationToken ct) => throw new NotSupportedException();

        public Task<AuditRun> ResumeRunAsync(Guid runId, CancellationToken ct) => throw new NotSupportedException();

        public Task<AuditRun?> FinishRunAsync(Guid runId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Lease(int failures = 0) : ITaskLease
    {
        public int Calls { get; private set; }

        public Task<LeaseState> RenewAsync(AuditTask task, TimeSpan lease, CancellationToken ct) =>
            ++Calls > failures ? Task.FromResult(LeaseState.Held) : Task.FromException<LeaseState>(new TimeoutException());
    }

    private sealed class Handler(TimeSpan work) : IStageHandler
    {
        public RunStage Stage => RunStage.Analyze;

        public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
        {
            await Task.Delay(work, ct);
            return new TaskOutcome.Completed();
        }
    }

    private sealed class BrokenConnection : System.Data.Common.DbException
    {
        public override bool IsTransient => true;
    }
}
