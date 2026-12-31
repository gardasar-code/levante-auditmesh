using System.Collections.Concurrent;
using System.Diagnostics;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.LoadTest;

/// <param name="Slots">Tasks at the same time.</param>
/// <param name="Tasks">Tasks that were done.</param>
/// <param name="Seconds">From the first claim to the last result.</param>
/// <param name="Efficiency">Share of the time in which the slots did the work itself.</param>
/// <param name="ClaimP50">Half of the claims took at most so many milliseconds.</param>
/// <param name="ClaimP95">The same for 95 %.</param>
/// <param name="Repeated">Tasks that were executed more than once. Nothing fails here, so it has to be zero.</param>
/// <param name="MostOfOneWorkspace">Tasks of one workspace at the same time.</param>
internal sealed record QueueResult(int Slots, int Tasks, double Seconds, double Efficiency, double ClaimP50, double ClaimP95, int Repeated, int MostOfOneWorkspace)
{
    public double TasksPerSecond => Tasks / Seconds;
}

/// <summary>
/// The real queue with work that only waits. So the numbers show what the queue costs, and not how fast a machine reads code. Agents take
/// minutes for a task: the pause here is much shorter, which is harder for the queue.
/// </summary>
internal static class QueueBenchmark
{
    public static async Task<QueueResult> RunAsync(string connection, int slots, int runs, int units, TimeSpan work, CancellationToken ct, int? workspaceLimit = null)
    {
        var watch = new Watch();
        var options = new QueueOptions { Workers = slots, AgentLimit = slots, WorkspaceLimit = workspaceLimit, PollDelay = TimeSpan.FromMilliseconds(50) };
        await using var services = LoadDatabase.CreateServices(connection, collection =>
        {
            collection.AddSingleton(options).AddSingleton(watch).AddScoped<QueueProcessor>();
            foreach (var stage in (RunStage[])[RunStage.Acquire, RunStage.Plan, RunStage.Analyze, RunStage.Reconcile, RunStage.Report])
            {
                collection.AddScoped<IStageHandler>(_ => new Pause(stage, units, work, watch));
            }
        });
        var ids = new HashSet<Guid>();
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(ct);
            var store = scope.ServiceProvider.GetRequiredService<ISettingsStore>();
            foreach (var name in (string[])["first", "second"])
            {
                var settings = Work.Settings(WorkspaceId.Parse($"{name}-{Guid.NewGuid():N}"[..14]), Enumerable.Range(0, runs).Select(static index => ($"repository-{index}", "/none")));
                await store.ApplyAsync(settings, ct);
                foreach (var repository in settings.Repositories)
                {
                    ids.Add(await Work.StartAsync(services, settings, repository.Id, $"load/{repository.Id}", ct));
                }
            }
        }

        var expected = ids.Count * (units + 4);
        var started = Stopwatch.GetTimestamp();
        await Task.WhenAll(Enumerable.Range(0, slots).Select(index => WorkAsync(services, $"slot-{index}", watch, expected, options.PollDelay, ct)));
        var seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;

        await using var check = services.CreateAsyncScope();
        var database = check.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var open = await database.Runs.CountAsync(row => ids.Contains(row.Id) && row.Status != RunStatus.Succeeded, ct);
        if (open > 0)
        {
            throw new InvalidOperationException($"{open} audits did not succeed.");
        }

        var claims = watch.Claims.Order().ToList();
        return new QueueResult(
            slots, expected, seconds, Math.Min(1, expected * work.TotalSeconds / (slots * seconds)), claims[claims.Count / 2], claims[claims.Count * 95 / 100],
            watch.Executions.Values.Count(static count => count > 1), watch.MostOfOneWorkspace);
    }

    private static async Task WorkAsync(ServiceProvider services, string name, Watch watch, int expected, TimeSpan pause, CancellationToken ct)
    {
        while (watch.Executions.Count < expected || watch.Running > 0)
        {
            await using var scope = services.CreateAsyncScope();
            watch.Begin();
            if (await scope.ServiceProvider.GetRequiredService<QueueProcessor>().ProcessNextAsync(name, ct) is null)
            {
                await Task.Delay(pause, ct);
            }
        }
    }

    internal sealed class Watch
    {
        private readonly AsyncLocal<StrongBox> _claim = new();
        private readonly ConcurrentDictionary<WorkspaceId, int> _workspaces = [];
        private int _running;

        public ConcurrentQueue<double> Claims { get; } = [];

        public ConcurrentDictionary<Guid, int> Executions { get; } = [];

        public int Running => Volatile.Read(ref _running);

        public int MostOfOneWorkspace { get; private set; }

        public void Begin() => _claim.Value = new StrongBox(Stopwatch.GetTimestamp());

        public void Enter(ClaimedTask task)
        {
            Claims.Enqueue(Stopwatch.GetElapsedTime(_claim.Value!.Started).TotalMilliseconds);
            Interlocked.Increment(ref _running);
            Executions.AddOrUpdate(task.Task.Id, 1, static (_, count) => count + 1);
            var together = _workspaces.AddOrUpdate(task.Run.Workspace, 1, static (_, count) => count + 1);
            lock (_workspaces)
            {
                MostOfOneWorkspace = Math.Max(MostOfOneWorkspace, together);
            }
        }

        public void Leave(ClaimedTask task)
        {
            _workspaces.AddOrUpdate(task.Run.Workspace, 0, static (_, count) => count - 1);
            Interlocked.Decrement(ref _running);
        }

        private sealed record StrongBox(long Started);
    }

    private sealed class Pause(RunStage stage, int units, TimeSpan work, Watch watch) : IStageHandler
    {
        public RunStage Stage => stage;

        public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
        {
            watch.Enter(task);
            try
            {
                await Task.Delay(work, ct);
                return new TaskOutcome.Completed(Next: stage == RunStage.Plan ? [.. Enumerable.Range(0, units).Select(static index => new NewTask(RunStage.Analyze, $"unit-{index}"))] : null);
            }
            finally
            {
                watch.Leave(task);
            }
        }
    }
}
