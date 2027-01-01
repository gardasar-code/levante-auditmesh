using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Workers;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Infrastructure.Artifacts;
using Levante.AuditMesh.LoadTest;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Api;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Integration.Queue;

/// <summary>Several processes of one installation.</summary>
public sealed class WorkerTests(PostgresFixture postgres) : IDisposable
{
    private readonly TemporaryDirectory _temporary = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Lose_And_Repeat_Nothing_When_A_Process_Is_Killed_In_The_Middle_Of_A_Task()
    {
        var result = await FailoverTest.RunAsync(
            await postgres.CreateEmptyAsync(Ct), _temporary.Path, workers: 2, audits: 6, kills: 1, TimeSpan.FromSeconds(6), Ct);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.Kills);
        Assert.InRange(result.Taken, 1, 2);
    }

    [Fact]
    public async Task Should_Serve_Only_Its_Health_When_The_Process_Is_A_Worker()
    {
        var connection = await postgres.CreateMigratedAsync(Ct);
        await BackgroundExtensions.ProvisionSchedulerAsync(connection, Ct);
        await using var worker = WorkerHost.Start(connection, new Dictionary<string, string>
        {
            ["Artifacts__Directory"] = _temporary.Combine("artifacts"),
            ["Sources__CacheDirectory"] = _temporary.Combine("cache"),
            ["Access__Tokens__0__Name"] = "admin",
            ["Access__Tokens__0__Sha256"] = Convert.ToHexStringLower(SHA256.HashData("synthetic-admin"u8)),
            ["Access__Tokens__0__Role"] = "Admin",
            ["Access__Tokens__0__Workspaces__0__Id"] = "shop",
        });
        await worker.WaitAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, await worker.GetAsync("/health/live", token: null, Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await worker.GetAsync("/api/v1/workspaces", token: null, Ct));
        foreach (var path in (string[])["/api/v1/workspaces", "/openapi/v1.json", "/mcp"])
        {
            Assert.Equal(HttpStatusCode.NotFound, await worker.GetAsync(path, "synthetic-admin", Ct));
        }
    }

    [Fact]
    public async Task Should_Share_The_Queue_Fairly_When_A_Workspace_Has_A_Limit()
    {
        var result = await QueueBenchmark.RunAsync(await postgres.CreateEmptyAsync(Ct), slots: 4, runs: 2, units: 5, TimeSpan.FromMilliseconds(50), Ct, workspaceLimit: 1);

        Assert.Equal((1, 0), (result.MostOfOneWorkspace, result.Repeated));
    }

    [Fact]
    public async Task Should_Take_No_Work_When_The_Files_The_Clock_Or_The_Schema_Are_Wrong()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var services = PostgresFixture.CreateServices(await postgres.CreateMigratedAsync(Ct), time);
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IWorkerStore>();

        // The first one decides, also when several start at once.
        Assert.Equal([null, null, null], await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var own = services.CreateAsyncScope();
            return await FindAsync(own.ServiceProvider, "artifacts");
        })));
        Assert.Equal(WorkerProblem.StorageDifferent, await FindAsync(scope.ServiceProvider, "other"));

        await File.WriteAllTextAsync(_temporary.Combine("artifacts", StorageMark.FileName), "damaged", Ct);
        Assert.Equal(WorkerProblem.StorageDifferent, await FindAsync(scope.ServiceProvider, "artifacts"));

        await store.ReplaceStorageAsync(await Mark("other").ReadOrCreateAsync(Ct), Ct);
        Assert.Null(await FindAsync(scope.ServiceProvider, "other"));

        // The clock of the test stands still, so it is a little behind already.
        time.Advance(WorkerAdmission.MaxClockDifference * 3);
        Assert.Equal(WorkerProblem.ClockWrong, await FindAsync(scope.ServiceProvider, "other"));

        await UpgradeAsync(scope.ServiceProvider);
        Assert.Equal(WorkerProblem.SchemaDifferent, await FindAsync(scope.ServiceProvider, "other"));

        Task<WorkerProblem?> FindAsync(IServiceProvider provider, string directory) =>
            ActivatorUtilities.CreateInstance<WorkerAdmission>(provider, Mark(directory)).FindProblemAsync(Ct);
        IStorageMark Mark(string directory) => new StorageMark(new ArtifactOptions { Directory = _temporary.Combine(directory) });
    }

    [Fact]
    public async Task Should_List_The_Process_And_Stop_Claiming_When_The_Schema_Was_Changed_By_A_Newer_Version()
    {
        await using var host = await AuditHost.CreateAsync(postgres, Ct);
        await host.Services.GetRequiredService<WorkerService>().CheckAsync(Ct);
        await host.Services.GetRequiredService<WorkerService>().CheckAsync(Ct);
        host.Services.GetRequiredService<SourceCacheWatch>().Check(Ct);
        await host.Services.GetRequiredService<WorkerService>().CheckAsync(Ct);
        using var admin = host.Client("admin");
        var worker = Assert.Single((await StateAsync()).GetProperty("workers").EnumerateArray());
        Assert.Equal((WorkerService.Name, 0, true), (worker.GetProperty("name").GetString(), worker.GetProperty("slots").GetInt32(), worker.GetProperty("agrees").GetBoolean()));
        Assert.Equal(0, worker.GetProperty("cache").GetProperty("mirrors").GetInt32());
        Assert.True(worker.GetProperty("cache").GetProperty("freeBytes").GetInt64() > 0);

        // Another process with another limit.
        await using var scope = host.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IWorkerStore>();
        var now = DateTimeOffset.UtcNow;
        await store.SaveAsync(new WorkerProcess { Id = Guid.NewGuid(), Name = "other/1", Version = "1.0.0", Slots = 2, Limits = "agents=9", StartedAt = now, SeenAt = now, Problem = WorkerProblem.ClockWrong }, Ct);
        await store.SaveAsync(new WorkerProcess { Id = Guid.NewGuid(), Name = "gone/1", Version = "1.0.0", Slots = 2, Limits = "agents=9", StartedAt = now, SeenAt = now.AddMinutes(-2) }, Ct);
        var state = await StateAsync();
        Assert.Equal(2, state.GetProperty("workers").GetArrayLength());
        Assert.Equal(["workerRefused", "workersDiffer"], state.GetProperty("alerts").EnumerateArray().Select(static item => item.GetString()).Intersect(["workerRefused", "workersDiffer"]));

        using var client = host.Client("operator");
        (await AuditHost.PostAsync(client, AuditHost.Runs, new { mode = "full" }, "one", Ct)).EnsureSuccessStatusCode();
        await UpgradeAsync(scope.ServiceProvider);
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ITaskQueue>().ClaimAsync("old", TimeSpan.FromMinutes(1), new ClaimLimits(2), Ct));
        Assert.Empty((await StateAsync()).GetProperty("workers").EnumerateArray());

        async Task<JsonElement> StateAsync() => JsonElement.Parse(await admin.GetStringAsync("/api/v1/system/state", Ct));
    }

    [Fact]
    public async Task Should_Refuse_One_More_Audit_When_Too_Many_Wait()
    {
        await using var host = await AuditHost.CreateAsync(postgres, Ct, ("Queue:MaxWaitingRuns", "1"));
        using var client = host.Client("operator");

        using var first = await StartAsync("one");
        using var second = await StartAsync("two");
        using var again = await StartAsync("one");

        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests, HttpStatusCode.Accepted), (first.StatusCode, second.StatusCode, again.StatusCode));
        using var runs = JsonDocument.Parse(await client.GetStringAsync(AuditHost.Runs, Ct));
        Assert.Equal(1, runs.RootElement.GetProperty("items").GetArrayLength());

        // The refused request left nothing behind, so the same key can be used when there is room.
        await host.WorkAsync(Ct);
        using var later = await StartAsync("two");
        Assert.Equal(HttpStatusCode.Accepted, later.StatusCode);

        Task<HttpResponseMessage> StartAsync(string key) => AuditHost.PostAsync(client, AuditHost.Runs, new { mode = "full" }, key, Ct);
    }

    public void Dispose() => _temporary.Dispose();

    /// <summary>What an old process sees after the migration of a newer version.</summary>
    private static Task UpgradeAsync(IServiceProvider services) => services.GetRequiredService<AuditMeshDbContext>().Database.ExecuteSqlAsync(
        $"""INSERT INTO auditmesh.migrations ("MigrationId", "ProductVersion") VALUES ('99991231000000_Newer', '99')""", Ct);
}
