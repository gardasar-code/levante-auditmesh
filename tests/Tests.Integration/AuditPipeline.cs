using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Artifacts;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Infrastructure.Sources;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Integration;

/// <summary>The real stages, queue, database and git over the synthetic repositories. Only the agent is a fake.</summary>
internal sealed class AuditPipeline : IAsyncDisposable
{
    private readonly TemporaryDirectory _temporary = new();
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _commits = [];
    private ServiceProvider _services = null!;

    public FakeTimeProvider Time { get; } = new(TestData.Now);

    public static async Task<AuditPipeline> CreateAsync(
        PostgresFixture postgres, CancellationToken ct, Func<WorkspaceSettings, WorkspaceSettings>? change = null, Action<IServiceCollection>? configure = null,
        ContextOptions? context = null, AgentOptions? limits = null, SandboxOptions? sandbox = null)
    {
        var pipeline = new AuditPipeline();
        foreach (var name in (string[])["orders-api", "orders-web", "orders-worker"])
        {
            pipeline._commits[name] = await SyntheticRepository.CreateAsync(name, pipeline.Repository(name), ct);
        }

        pipeline._services = PostgresFixture.CreateServices(
            await postgres.CreateMigratedAsync(ct),
            pipeline.Time,
            services =>
            {
                services.AddAuditPipeline(
                    new SourceOptions { CacheDirectory = pipeline._temporary.Combine("cache"), LocalRoots = [pipeline._temporary.Path] },
                    new ArtifactOptions { Directory = pipeline._temporary.Combine("artifacts") },
                    new QueueOptions(),
                    context ?? new ContextOptions(),
                    sandbox ?? new SandboxOptions(),
                    limits ?? new AgentOptions());
                configure?.Invoke(services);
            });
        var settings = pipeline.Settings();
        await pipeline.DoAsync<ISettingsStore, bool>((store, token) => store.ApplyAsync(change?.Invoke(settings) ?? settings, token), ct);
        return pipeline;
    }

    public string Artifacts => _temporary.Combine("artifacts");

    public string Repository(string name) => _temporary.Combine("sources", name);

    /// <summary>Id of a commit of the fixture by its name.</summary>
    public string Commit(string repository, string name) => _commits[repository][name];

    /// <summary>Moves the branch to a commit of the fixture. Later commits are not lost.</summary>
    public Task MoveAsync(string repository, string commit, CancellationToken ct) =>
        SyntheticRepository.GitAsync(Repository(repository), ct, "reset", "--quiet", "--hard", _commits[repository][commit]);

    public async Task CommitAsync(string repository, string file, string text, CancellationToken ct)
    {
        await File.WriteAllTextAsync(Path.Combine(Repository(repository), file), text, ct);
        await SyntheticRepository.GitAsync(Repository(repository), ct, "add", "--all");
        await SyntheticRepository.GitAsync(Repository(repository), ct, "commit", "--quiet", "--no-gpg-sign", "-m", file);
    }

    /// <summary>Starts a run and works until the queue is empty.</summary>
    public Task<AuditRun> RunAsync(CancellationToken ct, RunMode mode = RunMode.Full, params string[] repositories) => RunAsync(mode, repositories, change: null, ct);

    /// <param name="mode">Mode of the run.</param>
    /// <param name="repositories">Without them the whole workspace.</param>
    /// <param name="change">What an operator changes in the settings after the run was created.</param>
    /// <param name="ct">Cancellation.</param>
    public async Task<AuditRun> RunAsync(RunMode mode, string[] repositories, Func<WorkspaceSettings, WorkspaceSettings>? change, CancellationToken ct)
    {
        Time.Advance(TimeSpan.FromHours(1));
        var settings = (await DoAsync<ISettingsStore, WorkspaceSettings?>(static (store, token) => store.FindAsync(TestData.Shop, token), ct))!;
        var run = TestData.Run($"manual/{Guid.NewGuid()}") with
        {
            Mode = mode,
            Configuration = settings.ToJson(),
            ConfigurationHash = settings.Hash(),
            CreatedAt = Time.GetUtcNow(),
            Repositories = [.. settings.Repositories.Select(static item => item.Id).Where(id => repositories.Length == 0 || repositories.Contains(id.Value))],
        };
        await DoAsync<IRunStore, (AuditRun, bool)>((runs, token) => runs.AddAsync(run, token), ct);
        await DoAsync<ITaskQueue, bool>(
            async (queue, token) =>
            {
                await queue.AddAsync(run.Id, [new NewTask(RunStage.Acquire)], token);
                return true;
            },
            ct);
        if (change is not null)
        {
            await DoAsync<ISettingsStore, bool>((store, token) => store.ApplyAsync(change(settings), token), ct);
        }

        await WorkAsync(ct);
        return (await DoAsync<IRunStore, AuditRun?>((runs, token) => runs.FindAsync(TestData.Shop, run.Id, token), ct))!;
    }

    public async Task WorkAsync(CancellationToken ct)
    {
        while (await DoAsync<QueueProcessor, bool>(static async (processor, token) => await processor.ProcessNextAsync("test", token) is not null, ct))
        {
        }
    }

    public async Task<T> DoAsync<TService, T>(Func<TService, CancellationToken, Task<T>> action, CancellationToken ct)
        where TService : notnull
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>(), ct);
    }

    public Task<List<T>> QueryAsync<T>(Func<AuditMeshDbContext, IQueryable<T>> query, CancellationToken ct) =>
        DoAsync<AuditMeshDbContext, List<T>>((database, token) => query(database).ToListAsync(token), ct);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _temporary.Dispose();
    }

    private WorkspaceSettings Settings() => new()
    {
        Id = TestData.Shop,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories = [.. _commits.Keys.Select(name => new RepositorySettings
        {
            Id = RepositoryId.Parse(name),
            Source = new SourceSettings { Kind = SourceKind.Local, Path = Repository(name) },
            Branch = SyntheticRepository.Branch,
            Profiles = AuditProfiles.All,
            Exclude = [],
            Tags = [],
        })],
        Groups = [],
        Relationships = [],
        Schedules = [],
    };
}
