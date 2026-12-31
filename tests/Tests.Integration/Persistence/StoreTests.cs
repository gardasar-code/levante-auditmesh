using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Persistence;

public sealed class StoreTests(PostgresFixture postgres) : IAsyncLifetime
{
    private ServiceProvider _services = null!;

    public async ValueTask InitializeAsync()
    {
        _services = PostgresFixture.CreateServices(await postgres.CreateMigratedAsync(TestContext.Current.CancellationToken));
        await InScopeAsync(static async (services, ct) =>
        {
            var database = services.GetRequiredService<AuditMeshDbContext>();
            database.Add(TestData.Workspace());
            return await database.SaveChangesAsync(ct);
        });
    }

    [Fact]
    public async Task Should_Create_One_Run_When_The_Same_Trigger_Arrives_In_Parallel()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => InScopeAsync(
            static (services, ct) => services.GetRequiredService<IRunStore>().AddAsync(TestData.Run(), ct))));

        Assert.Single(results, static result => result.Created);
        Assert.Single(results.Select(static result => result.Run.Id).Distinct());
    }

    [Fact]
    public async Task Should_Refuse_When_The_Run_Changed_After_It_Was_Read()
    {
        var run = TestData.Run();
        await InScopeAsync((services, ct) => services.GetRequiredService<IRunStore>().AddAsync(run, ct));
        var started = run.ChangeStatus(RunStatus.Running, null, TestData.Now);

        await UpdateAsync(started);
        var conflict = await Assert.ThrowsAsync<VersionConflictException>(
            () => UpdateAsync(run.ChangeStatus(RunStatus.Cancelled, "By request", TestData.Now)));

        Assert.Equal(2, conflict.Actual);
        var stored = await InScopeAsync((services, ct) => services.GetRequiredService<IRunStore>().FindAsync(run.Workspace, run.Id, ct));
        Assert.Equal((RunStatus.Running, TestData.Now, 2L), (stored!.Status, stored.StartedAt, stored.Version));
        Assert.Null(await InScopeAsync(
            (services, ct) => services.GetRequiredService<IRunStore>().FindAsync(WorkspaceId.Parse("other"), run.Id, ct)));
    }

    [Fact]
    public async Task Should_Execute_Once_When_The_Same_Command_Arrives_In_Parallel()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ExecuteAsync(new Start("key"))));

        Assert.Single(results.Distinct());
        Assert.Equal((1, 1, 1), await CountAsync());
    }

    [Fact]
    public async Task Should_Leave_Nothing_When_The_Command_Fails()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => ExecuteAsync(new Start("key", Fail: true)));

        Assert.Equal((0, 0, 0), await CountAsync());
    }

    [Fact]
    public async Task Should_Protect_The_Identity_When_Two_Findings_Have_One_Fingerprint()
    {
        await AddAsync(TestData.Finding());

        await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(TestData.Finding()));
        await AddAsync(TestData.Finding("f2"));
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private Task<Guid> ExecuteAsync(Start command) => InScopeAsync((services, ct) =>
        new CommandExecutor(services.GetRequiredService<ICommandJournal>(), TimeProvider.System).ExecuteAsync(
            new AccessContext
            {
                Actor = "tester",
                Role = Role.Operator,
                Channel = AccessChannel.Rest,
                Grants = [new WorkspaceGrant { Workspace = TestData.Shop }],
            },
            command,
            async (start, token) =>
            {
                var (run, _) = await services.GetRequiredService<IRunStore>().AddAsync(TestData.Run(Guid.NewGuid().ToString()), token);
                return start.Fail ? throw new TimeoutException() : run.Id;
            },
            ct));

    private Task<(int Runs, int Commands, int Audit)> CountAsync() => InScopeAsync(static async (services, ct) =>
    {
        var database = services.GetRequiredService<AuditMeshDbContext>().Database;
        return (
            await database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM auditmesh.runs").SingleAsync(ct),
            await database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM auditmesh.commands").SingleAsync(ct),
            await database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM auditmesh.audit_log").SingleAsync(ct));
    });

    private Task UpdateAsync(AuditRun run) => InScopeAsync(async (services, ct) =>
    {
        await services.GetRequiredService<IRunStore>().UpdateAsync(run, ct);
        return true;
    });

    private Task AddAsync(object row) => InScopeAsync((services, ct) =>
    {
        var database = services.GetRequiredService<AuditMeshDbContext>();
        database.Add(row);
        return database.SaveChangesAsync(ct);
    });

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider, TestContext.Current.CancellationToken);
    }

    private sealed record Start(string IdempotencyKey, bool Fail = false) : ICommand
    {
        public static string Name => "start";

        public string Subject => "shop";

        public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, TestData.Shop);
    }
}
