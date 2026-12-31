using System.Runtime.CompilerServices;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Levante.AuditMesh.Tests.Integration.Operations;

/// <summary>Something under an audit breaks. It has to go on by itself and to give the same result.</summary>
public sealed class FailureTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Go_On_When_The_Files_Can_Be_Written_Again()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "The rights of files do not stop this user.");
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        Directory.CreateDirectory(pipeline.Artifacts);
        SetMode(UnixFileMode.UserRead | UnixFileMode.UserExecute);
        AuditRun run;
        try
        {
            run = await pipeline.RunAsync(Ct, repositories: "orders-api");
        }
        finally
        {
            SetMode(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.False(run.Status.IsFinal());
        Assert.Empty(await pipeline.QueryAsync(static database => database.Findings, Ct));
        // The reason names the kind of the error only: a message would have the path.
        var error = (await pipeline.QueryAsync(static database => database.Tasks.Where(static row => row.Error != null).Select(static row => row.Error!), Ct))[0];
        Assert.Equal("Unexpected error: UnauthorizedAccessException.", error);

        Assert.Equal(RunStatus.Succeeded, (await FinishAsync(pipeline, run.Id)).Status);
        Assert.NotEmpty(await pipeline.QueryAsync(static database => database.Findings, Ct));

        void SetMode(UnixFileMode mode)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(pipeline.Artifacts, mode);
            }
        }
    }

    [Fact]
    public async Task Should_Lose_And_Repeat_Nothing_When_The_Database_Drops_Every_Connection()
    {
        string connection = string.Empty;
        var provider = new InterruptingProvider(async ct =>
        {
            await using var source = NpgsqlDataSource.Create(connection);
            await using var command = source.CreateCommand("SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()");
            await command.ExecuteScalarAsync(ct);
        });
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct, configure: services => services.Replace(ServiceDescriptor.Singleton<IAgentProvider>(provider)));
        connection = await pipeline.DoAsync<AuditMeshDbContext, string>(static (database, _) => Task.FromResult(database.Database.GetConnectionString()!), Ct);

        var broken = await pipeline.RunAsync(Ct, repositories: "orders-api");
        Assert.False(broken.Status.IsFinal());
        Assert.Contains("Exception", Assert.Single(await pipeline.QueryAsync(static database => database.Attempts.Where(static row => row.Error != null), Ct)).Error);

        var run = await FinishAsync(pipeline, broken.Id);
        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));

        await using var undisturbed = await AuditPipeline.CreateAsync(postgres, Ct);
        await undisturbed.RunAsync(Ct, repositories: "orders-api");
        Assert.Equal(await FindingsAsync(undisturbed), await FindingsAsync(pipeline));
    }

    private static Task<List<string>> FindingsAsync(AuditPipeline pipeline) =>
        pipeline.QueryAsync(static database => database.Findings.OrderBy(static row => row.Fingerprint).Select(static row => row.Fingerprint), Ct);

    /// <summary>Time passes: leases end and the next attempts begin.</summary>
    private static async Task<AuditRun> FinishAsync(AuditPipeline pipeline, Guid id)
    {
        for (var i = 0; i < 50; i++)
        {
            pipeline.Time.Advance(TimeSpan.FromMinutes(10));
            await pipeline.WorkAsync(Ct);
            if (await pipeline.DoAsync<IRunStore, AuditRun?>((runs, ct) => runs.FindAsync(TestData.Shop, id, ct), Ct) is { } run && run.Status.IsFinal())
            {
                return run;
            }
        }

        throw new TimeoutException("The run did not end.");
    }

    private sealed class InterruptingProvider(Func<CancellationToken, Task> interrupt) : IAgentProvider
    {
        private readonly FakeAgentProvider _inner = new();
        private bool _interrupted;

        public string Id => _inner.Id;

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => _inner.ProbeAsync(ct);

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            if (!_interrupted)
            {
                _interrupted = true;
                await interrupt(ct);
            }

            await foreach (var item in _inner.ExecuteAsync(request, ct))
            {
                yield return item;
            }
        }
    }
}
