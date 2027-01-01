using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Integration.Queue;

public sealed class QueueTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
    private static readonly RepositoryId Api = RepositoryId.Parse("api");
    private static readonly RepositoryId Web = RepositoryId.Parse("web");

    private readonly FakeTimeProvider _time = new(TestData.Now);
    private string _connection = null!;
    private ServiceProvider _services = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = await postgres.CreateMigratedAsync(TestContext.Current.CancellationToken);
        _services = PostgresFixture.CreateServices(_connection, _time, static services => services.AddSingleton(new QueueOptions()));
        await DoAsync<ISettingsStore, bool>((store, ct) => store.ApplyAsync(Settings(), ct));
    }

    [Fact]
    public async Task Should_Go_Through_All_Stages_When_Every_Task_Succeeds()
    {
        var run = await StartAsync("one", Api);
        List<string> done = [];

        while (await ClaimAsync() is { } claimed)
        {
            done.Add($"{claimed.Task.Stage}/{claimed.Task.Key}");
            Assert.True(await FinishAsync(claimed, claimed.Task.Stage == RunStage.Plan
                ? new TaskOutcome.Completed(Next: [new NewTask(RunStage.Analyze, "a"), new NewTask(RunStage.Analyze, "b")])
                : new TaskOutcome.Completed()));
        }

        Assert.Equal(["Acquire/all", "Plan/all", "Analyze/a", "Analyze/b", "Reconcile/all", "Report/all"], done);
        Assert.Equal(RunStatus.Succeeded, (await GetAsync(run)).Status);
    }

    [Fact]
    public async Task Should_Store_No_Result_When_The_Schema_Was_Changed_During_The_Work()
    {
        await StartAsync("one", Api);
        var claimed = (await ClaimAsync())!;
        await DoAsync<AuditMeshDbContext, int>(static (database, ct) => database.Database.ExecuteSqlAsync(
            $"""INSERT INTO auditmesh.migrations ("MigrationId", "ProductVersion") VALUES ('99991231000000_Newer', '99')""", ct));
        var written = false;

        Assert.False(await FinishAsync(claimed, new TaskOutcome.Completed(Commit: _ => { written = true; return Task.CompletedTask; })));

        Assert.False(written);
    }

    [Fact]
    public async Task Should_Be_Partial_When_One_Unit_Failed_Or_Left_A_Gap()
    {
        var run = await StartAsync("one", Api);

        while (await ClaimAsync() is { } claimed)
        {
            await FinishAsync(claimed, claimed.Task switch
            {
                { Stage: RunStage.Plan } => new TaskOutcome.Completed(Next: [new NewTask(RunStage.Analyze, "a"), new NewTask(RunStage.Analyze, "b")]),
                { Key: "b" } => new TaskOutcome.Failed("Malformed answer."),
                _ => new TaskOutcome.Completed(),
            });
        }

        var stored = await GetAsync(run);
        Assert.Equal((RunStatus.Partial, "1 task(s) failed: Malformed answer."), (stored.Status, stored.StatusReason));
    }

    [Fact]
    public async Task Should_Refuse_The_Late_Result_When_The_Worker_Lost_The_Task()
    {
        await StartAsync("one", Api);
        var lost = (await ClaimAsync("first"))!;
        Assert.Null(await ClaimAsync("second"));
        _time.Advance(Lease);

        // Another process: the queue is in the database only.
        await using var restarted = PostgresFixture.CreateServices(_connection, _time);
        await using var scope = restarted.CreateAsyncScope();
        var taken = await scope.ServiceProvider.GetRequiredService<ITaskQueue>().ClaimAsync("second", Lease, new ClaimLimits(2), TestContext.Current.CancellationToken);

        Assert.Equal((lost.Task.Id, 2L), (taken!.Task.Id, taken.Task.Fencing));
        Assert.Equal(LeaseState.Lost, await RenewAsync(lost));
        var written = false;
        Assert.False(await FinishAsync(lost, new TaskOutcome.Completed(Commit: _ => { written = true; return Task.CompletedTask; })));
        Assert.False(written);
        Assert.True(await FinishAsync(taken, new TaskOutcome.Completed("""{"by":"second"}""")));
        Assert.False(await FinishAsync(taken, new TaskOutcome.Completed()));
        var attempts = await DoAsync<AuditMeshDbContext, List<TaskAttempt>>(
            (database, ct) => database.Attempts.Where(row => row.TaskId == lost.Task.Id).OrderBy(static row => row.Fencing).ToListAsync(ct));
        Assert.Equal([("first", null), ("second", AuditTaskStatus.Completed)], attempts.Select(static row => (row.Worker, row.Outcome)));
    }

    [Fact]
    public async Task Should_Fail_The_Run_When_Workers_Keep_Disappearing()
    {
        var run = await StartAsync("one", Api);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.NotNull(await ClaimAsync());
            _time.Advance(Lease);
        }

        Assert.Null(await ClaimAsync());

        var stored = await GetAsync(run);
        Assert.Equal((RunStatus.Failed, "Acquire: The worker stopped during the last attempt."), (stored.Status, stored.StatusReason));
    }

    [Fact]
    public async Task Should_Leave_Nothing_When_The_Commit_Of_A_Task_Breaks()
    {
        await StartAsync("one", Api);
        var claimed = (await ClaimAsync())!;

        await Assert.ThrowsAsync<TimeoutException>(() => FinishAsync(claimed, new TaskOutcome.Completed(Commit: static _ => throw new TimeoutException())));

        Assert.Equal(LeaseState.Held, await RenewAsync(claimed));
        Assert.True(await FinishAsync(claimed, new TaskOutcome.Completed()));
    }

    [Fact]
    public async Task Should_Wait_And_Then_Fail_When_Attempts_Are_Used_Up()
    {
        var run = await StartAsync("one", Api);
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.Null(attempt > 1 ? await ClaimAsync() : null);
            _time.Advance(TimeSpan.FromSeconds(10));
            await FinishAsync((await ClaimAsync())!, new TaskOutcome.Retry("No connection.", TimeSpan.FromSeconds(10)));
        }

        Assert.Equal(RunStatus.Failed, (await GetAsync(run)).Status);
    }

    [Fact]
    public async Task Should_Not_Run_Together_When_Runs_Share_A_Repository()
    {
        var first = await StartAsync("one", Api);
        await StartAsync("two", Api, Web);
        var other = await StartAsync("three", Web);

        var claims = await Task.WhenAll(Enumerable.Range(0, 6).Select(index => ClaimAsync("w" + index)));

        // "two" shares a repository with both.
        var runs = claims.OfType<ClaimedTask>().Select(static item => item.Run.Id).ToList();
        Assert.Equal(runs.Distinct().Count(), runs.Count);
        Assert.Equal(new[] { first, other }.Order(), runs.Order());
    }

    [Fact]
    public async Task Should_Not_Exceed_The_Limit_When_Many_Tasks_Need_An_Agent()
    {
        await StartAsync("one", Api);
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Completed());
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Completed(
            Next: [.. Enumerable.Range(0, 5).Select(static index => new NewTask(RunStage.Analyze, "u" + index))]));

        var claims = await Task.WhenAll(Enumerable.Range(0, 5).Select(index => ClaimAsync("w" + index)));

        Assert.Equal(2, claims.Count(static item => item is not null));
    }

    [Fact]
    public async Task Should_Stop_When_A_Run_Is_Cancelled()
    {
        var waiting = await StartAsync("one", Api);
        var running = await StartAsync("two", Web);
        var access = Access(Role.Operator);

        Assert.Equal(RunStatus.Cancelled, (await DoAsync<RunCommands, RunReference>(
            (commands, ct) => commands.CancelAsync(access, new CancelRun("c1", TestData.Shop, waiting), ct))).Status);
        var claimed = (await ClaimAsync())!;
        Assert.Equal(running, claimed.Run.Id);
        Assert.Equal(RunStatus.Running, (await DoAsync<RunCommands, RunReference>(
            (commands, ct) => commands.CancelAsync(access, new CancelRun("c2", TestData.Shop, running), ct))).Status);
        Assert.Equal(LeaseState.CancelRequested, await RenewAsync(claimed));
        Assert.True(await FinishAsync(claimed, new TaskOutcome.Cancelled()));

        Assert.Equal(RunStatus.Cancelled, (await GetAsync(running)).Status);
        Assert.Null(await ClaimAsync());
    }

    [Fact]
    public async Task Should_Show_The_Reason_And_Continue_When_A_Run_Is_Blocked_Or_Deferred()
    {
        var run = await StartAsync("one", Api);
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Blocked("The credential was revoked."));
        var blocked = await GetAsync(run);
        Assert.Equal((RunStatus.Blocked, "The credential was revoked."), (blocked.Status, blocked.StatusReason));
        Assert.Null(await ClaimAsync());

        await DoAsync<RunCommands, RunReference>((commands, ct) => commands.ResumeAsync(Access(Role.Operator), new ResumeRun("r", TestData.Shop, run), ct));
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Deferred("The quota is used up.", _time.GetUtcNow().AddHours(1)));
        var deferred = await GetAsync(run);
        Assert.Equal((RunStatus.Deferred, "The quota is used up."), (deferred.Status, deferred.StatusReason));
        Assert.Null(await ClaimAsync());

        _time.Advance(TimeSpan.FromHours(1));
        Assert.True(await FinishAsync((await ClaimAsync())!, new TaskOutcome.Completed()));
        Assert.Equal(RunStatus.Running, (await GetAsync(run)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Should_Finish_With_The_Answers_It_Has_When_An_Operator_Gives_Up_The_Rest(bool deferred)
    {
        var run = await StartAsync("one", Api);
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Completed());
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Completed(Next: [new NewTask(RunStage.Analyze, "a"), new NewTask(RunStage.Analyze, "b")]));
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Completed());
        await FinishAsync((await ClaimAsync())!, deferred ? new TaskOutcome.Deferred("The quota is used up.", _time.GetUtcNow().AddDays(1)) : new TaskOutcome.Blocked("The account is closed."));
        Assert.Equal(deferred ? RunStatus.Deferred : RunStatus.Blocked, (await GetAsync(run)).Status);

        await Assert.ThrowsAsync<AccessForbiddenException>(() => EndAsync(Role.Viewer, "1"));
        Assert.Equal(RunStatus.Queued, (await EndAsync(Role.Operator, "2")).Status);
        Assert.Equal(RunStatus.Queued, (await EndAsync(Role.Operator, "2")).Status);

        foreach (var stage in (RunStage[])[RunStage.Reconcile, RunStage.Report])
        {
            var claimed = (await ClaimAsync())!;
            Assert.Equal(stage, claimed.Task.Stage);
            await FinishAsync(claimed, new TaskOutcome.Completed());
        }

        var stored = await GetAsync(run);
        Assert.Equal((RunStatus.Partial, "1 task(s) failed: Left out by request."), (stored.Status, stored.StatusReason));
        Assert.Equal(RunStatus.Partial, (await EndAsync(Role.Operator, "3")).Status);

        Task<RunReference> EndAsync(Role role, string key) =>
            DoAsync<RunCommands, RunReference>((commands, ct) => commands.FinishAsync(Access(role), new FinishRun(key, TestData.Shop, run), ct));
    }

    [Fact]
    public async Task Should_Refuse_To_Finish_When_No_Agent_Has_Answered()
    {
        var run = await StartAsync("one", Api);
        await FinishAsync((await ClaimAsync())!, new TaskOutcome.Blocked("The credential was revoked."));

        await Assert.ThrowsAsync<InvalidCommandException>(() =>
            DoAsync<RunCommands, RunReference>((commands, ct) => commands.FinishAsync(Access(Role.Operator), new FinishRun("f", TestData.Shop, run), ct)));

        Assert.Equal(RunStatus.Blocked, (await GetAsync(run)).Status);
    }

    [Fact]
    public async Task Should_Create_One_Run_When_The_Planned_Moment_Arrives_Twice()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ScheduledAsync()));
        Assert.Single(results.Select(static item => item!.Id).Distinct());

        await DoAsync<RunCommands, ScheduleState>((commands, ct) =>
            commands.PauseAsync(Access(Role.Operator), new PauseSchedule("p", TestData.Shop, "nightly", true, 1), ct));
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Null(await ScheduledAsync());
        await Assert.ThrowsAsync<VersionConflictException>(() => DoAsync<RunCommands, ScheduleState>((commands, ct) =>
            commands.PauseAsync(Access(Role.Operator), new PauseSchedule("p2", TestData.Shop, "nightly", false, 1), ct)));

        Task<RunReference?> ScheduledAsync() => DoAsync<RunCommands, RunReference?>(
            (commands, ct) => commands.StartScheduledAsync(TestData.Shop, "nightly", _time.GetUtcNow(), ct));
    }

    [Fact]
    public async Task Should_Refuse_When_The_Caller_May_Not_Change_The_Run()
    {
        var run = await StartAsync("one", Api, Web);
        var limited = Access(Role.Operator, Api);

        await Assert.ThrowsAsync<AccessForbiddenException>(() => StartAsync("two", Access(Role.Viewer), Api));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => StartAsync("two", limited, Web));
        await Assert.ThrowsAsync<AccessForbiddenException>(() => StartAsync("two", limited));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => DoAsync<RunCommands, RunReference>(
            (commands, ct) => commands.CancelAsync(limited, new CancelRun("c", TestData.Shop, run), ct)));
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    internal static WorkspaceSettings Settings(string cron = "0 0 4 * * ?") => new()
    {
        Id = TestData.Shop,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories = [.. ((RepositoryId[])[Api, Web]).Select(static id => new RepositorySettings
        {
            Id = id, Source = new SourceSettings { Kind = SourceKind.Local, Path = $"/sources/{id}" }, Branch = "main", Profiles = AuditProfiles.All, Exclude = [], Tags = [],
        })],
        Groups = [],
        Relationships = [],
        Schedules = [new ScheduleSettings { Id = "nightly", Mode = RunMode.Full, Cron = cron, TimeZone = "UTC" }],
    };

    private static AccessContext Access(Role role, params RepositoryId[] repositories) => new()
    {
        Actor = "tester",
        Role = role,
        Channel = AccessChannel.Rest,
        Grants = [new WorkspaceGrant { Workspace = TestData.Shop, Repositories = repositories.Length == 0 ? null : repositories.ToHashSet() }],
    };

    private Task<Guid> StartAsync(string key, params RepositoryId[] repositories) => StartAsync(key, Access(Role.Operator), repositories);

    private async Task<Guid> StartAsync(string key, AccessContext access, params RepositoryId[] repositories) => (await DoAsync<RunCommands, RunReference>(
        (commands, ct) => commands.StartAsync(
            access, new StartRun { IdempotencyKey = key, Workspace = TestData.Shop, Mode = RunMode.Full, Repositories = repositories }, ct))).Id;

    private Task<ClaimedTask?> ClaimAsync(string worker = "worker") => DoAsync<ITaskQueue, ClaimedTask?>((queue, ct) => queue.ClaimAsync(worker, Lease, new ClaimLimits(2), ct));

    private Task<bool> FinishAsync(ClaimedTask claimed, TaskOutcome outcome) => DoAsync<ITaskQueue, bool>((queue, ct) => queue.FinishAsync(claimed.Task, outcome, ct));

    private Task<LeaseState> RenewAsync(ClaimedTask claimed) =>
        _services.GetRequiredService<ITaskLease>().RenewAsync(claimed.Task, Lease, TestContext.Current.CancellationToken);

    private async Task<AuditRun> GetAsync(Guid id) => (await DoAsync<IRunStore, AuditRun?>((runs, ct) => runs.FindAsync(TestData.Shop, id, ct)))!;

    private async Task<T> DoAsync<TService, T>(Func<TService, CancellationToken, Task<T>> action)
        where TService : notnull
    {
        await using var scope = _services.CreateAsyncScope();
        var service = typeof(TService) == typeof(RunCommands)
            ? (TService)(object)ActivatorUtilities.CreateInstance<RunCommands>(
                scope.ServiceProvider, ActivatorUtilities.CreateInstance<CommandExecutor>(scope.ServiceProvider))
            : scope.ServiceProvider.GetRequiredService<TService>();
        return await action(service, TestContext.Current.CancellationToken);
    }
}
