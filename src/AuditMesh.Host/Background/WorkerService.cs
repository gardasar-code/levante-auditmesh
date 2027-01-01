using System.Data.Common;
using System.Reflection;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Workers;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Levante.AuditMesh.Host.Background;

/// <summary>
/// Checks again and again whether this process may take work, and tells the installation that it lives. While the answer is unknown the
/// process keeps the last one: the claim itself needs the database anyway.
/// </summary>
internal sealed partial class WorkerService(IServiceScopeFactory scopes, QueueOptions options, StartupGate gate, SourceCacheWatch cache, TimeProvider time, ILogger<WorkerService> logger)
    : BackgroundService, IHealthCheck
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private readonly Guid _id = Guid.CreateVersion7();
    private readonly DateTimeOffset _started = time.GetUtcNow();
    private volatile Answer? _last;

    public static string Name { get; } = $"{Environment.MachineName}/{Environment.ProcessId}";

    /// <summary>False also before the first check.</summary>
    public bool MayWork => _last is { Problem: null };

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) => Task.FromResult(
        _last is not { } last ? HealthCheckResult.Unhealthy("The process has not been checked yet.")
        : last.Problem is { } problem ? HealthCheckResult.Unhealthy($"The process takes no work: {problem}.")
        : HealthCheckResult.Healthy());

    /// <summary>One look.</summary>
    public async Task CheckAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var problem = await scope.ServiceProvider.GetRequiredService<WorkerAdmission>().FindProblemAsync(ct);
        if (_last is null || _last.Problem != problem)
        {
            LogState(Name, problem?.ToString() ?? "ready");
        }

        _last = new Answer(problem);
        if (problem == WorkerProblem.SchemaDifferent)
        {
            // The table can look different too.
            return;
        }

        await scope.ServiceProvider.GetRequiredService<IWorkerStore>().SaveAsync(
            new WorkerProcess
            {
                Id = _id,
                Name = Name,
                Version = typeof(WorkerService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0],
                Slots = options.Workers,
                Limits = options.Shared,
                StartedAt = _started,
                SeenAt = time.GetUtcNow(),
                Problem = problem,
                Cache = cache.Last,
            },
            ct);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWorkerStore>().RemoveAsync(_id, cancellationToken);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException or OperationCanceledException)
        {
            // Without this the process is listed for another minute.
            LogNotChecked(exception.GetType().Name);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gate.WaitAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await CheckAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogNotChecked(exception.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(LogLevel.Information, "Process {Name}: {State}")]
    private partial void LogState(string name, string state);

    [LoggerMessage(LogLevel.Warning, "The process could not be checked: {Reason}")]
    private partial void LogNotChecked(string reason);

    private sealed record Answer(WorkerProblem? Problem);
}
