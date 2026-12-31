using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.LoadTest;

/// <summary>Audits that a load consists of, and what has to be true when they are over.</summary>
internal static class Work
{
    public static WorkspaceSettings Settings(WorkspaceId workspace, IEnumerable<(string Id, string Path)> repositories) => new()
    {
        Id = workspace,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories = [.. repositories.Select(static item => new RepositorySettings
        {
            Id = RepositoryId.Parse(item.Id),
            Source = new SourceSettings { Kind = SourceKind.Local, Path = item.Path },
            Branch = "main",
            Profiles = AuditProfiles.All,
            Exclude = [],
            Tags = [],
        })],
        Groups = [],
        Relationships = [],
        Schedules = [],
    };

    public static async Task<Guid> StartAsync(IServiceProvider services, WorkspaceSettings settings, RepositoryId repository, string key, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var now = TimeProvider.System.GetUtcNow();
        var run = new AuditRun
        {
            Id = Guid.CreateVersion7(now),
            Workspace = settings.Id,
            Repositories = [repository],
            Mode = RunMode.Full,
            Trigger = RunTrigger.Manual,
            TriggerKey = key,
            RequestedBy = "load",
            Configuration = settings.ToJson(),
            ConfigurationHash = settings.Hash(),
            CreatedAt = now,
        };
        await scope.ServiceProvider.GetRequiredService<IRunStore>().AddAsync(run, ct);
        await scope.ServiceProvider.GetRequiredService<ITaskQueue>().AddAsync(run.Id, [new NewTask(RunStage.Acquire)], ct);
        return run.Id;
    }
}
