using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Levante.AuditMesh.Tests.Integration.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Levante.AuditMesh.Tests.Integration.Sources;

public sealed class AcquireTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly CommitSha First = CommitSha.Parse(new string('1', 40));
    private static readonly CommitSha Second = CommitSha.Parse(new string('2', 40));

    private readonly ISourceStore _sources = Substitute.For<ISourceStore>();
    private ServiceProvider _services = null!;
    private AsyncServiceScope _scope;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IRunStore Runs => _scope.ServiceProvider.GetRequiredService<IRunStore>();

    public async ValueTask InitializeAsync()
    {
        _services = PostgresFixture.CreateServices(await postgres.CreateMigratedAsync(Ct));
        _scope = _services.CreateAsyncScope();
        await _scope.ServiceProvider.GetRequiredService<ISettingsStore>().ApplyAsync(QueueTests.Settings(), Ct);
        Head(First);
        _sources.FindBaselineProblemAsync(default, default!, default, default, Ct).ReturnsForAnyArgs((string?)null);
    }

    [Fact]
    public async Task Should_Compare_With_The_Last_Finished_Run_When_The_Run_Is_Incremental()
    {
        var first = await AcquireAsync("one", RunMode.Incremental);
        Assert.All(first, static row => Assert.Equal((First, null, "There is no finished audit of this branch."), (row.Commit, row.Baseline, row.FullReason)));

        // A failed run proves nothing and is not a baseline.
        Head(Second);
        await FinishAsync("one", RunStatus.Partial);
        await AcquireAsync("two", RunMode.Full);
        await FinishAsync("two", RunStatus.Failed);

        Assert.All(await AcquireAsync("three", RunMode.Incremental), static row => Assert.Equal((Second, First, null), (row.Commit, row.Baseline, row.FullReason)));

        _sources.FindBaselineProblemAsync(default, default!, default, default, Ct).ReturnsForAnyArgs("The history was rewritten.");
        Assert.All(await AcquireAsync("four", RunMode.Incremental), static row => Assert.Equal((null, "The history was rewritten."), (row.Baseline, row.FullReason)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Should_Name_The_Repository_And_Store_Nothing_When_A_Source_Cannot_Be_Read(bool retryable)
    {
        _sources.AcquireAsync(default, Arg.Is<RepositorySettings>(static item => item.Id.Value == "web"), Ct)
            .ThrowsAsyncForAnyArgs(new SourceException("No access.", retryable));

        var outcome = await ExecuteAsync("one", RunMode.Full);

        Assert.Equal("api: No access.", retryable ? Assert.IsType<TaskOutcome.Retry>(outcome).Error : Assert.IsType<TaskOutcome.Blocked>(outcome).Error);
        Assert.Empty(await _scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Snapshots.ToListAsync(Ct));
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private void Head(CommitSha commit) =>
        _sources.AcquireAsync(default, default!, Ct).ReturnsForAnyArgs(new SourceRevision("main", commit, commit));

    private async Task<TaskOutcome> ExecuteAsync(string key, RunMode mode)
    {
        var settings = QueueTests.Settings();
        var run = TestData.Run(key) with { Mode = mode, Configuration = settings.ToJson(), Status = RunStatus.Running };
        await Runs.AddAsync(run, Ct);
        var task = new AuditTask { Id = Guid.CreateVersion7(), RunId = run.Id, Stage = RunStage.Acquire, Key = NewTask.Whole, Input = "{}", AvailableAt = TestData.Now };
        return await new AcquireHandler(_sources, Runs).ExecuteAsync(new ClaimedTask(task, run), Ct);
    }

    private async Task<IReadOnlyList<RunSnapshot>> AcquireAsync(string key, RunMode mode)
    {
        await Assert.IsType<TaskOutcome.Completed>(await ExecuteAsync(key, mode)).Commit!(Ct);
        var rows = await Runs.ListSnapshotsAsync(await IdAsync(key), Ct);
        Assert.Equal(2, rows.Count);
        return rows;
    }

    private async Task FinishAsync(string key, RunStatus status) =>
        await Runs.UpdateAsync((await Runs.FindAsync(TestData.Shop, await IdAsync(key), Ct))!.ChangeStatus(status, null, TestData.Now), Ct);

    private Task<Guid> IdAsync(string key) => _scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Runs
        .Where(row => row.TriggerKey == key).Select(static row => row.Id).SingleAsync(Ct);
}
