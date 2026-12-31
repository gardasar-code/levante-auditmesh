using System.Diagnostics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.LoadTest;

/// <param name="Workers">Processes at the same time.</param>
/// <param name="Audits">Audits that were asked for.</param>
/// <param name="Kills">Processes that were killed in the middle of a task.</param>
/// <param name="Seconds">Until the last audit was finished.</param>
/// <param name="Taken">Tasks another process had to begin again.</param>
/// <param name="LongestTakeover">Seconds between the start of a lost attempt and the start of the next one.</param>
/// <param name="Errors">Why tasks were tried again although their process lived.</param>
/// <param name="Violations">What must never happen. Empty in a good result.</param>
internal sealed record FailoverResult(int Workers, int Audits, int Kills, double Seconds, int Taken, double LongestTakeover, IReadOnlyList<string> Errors, IReadOnlyList<string> Violations);

/// <summary>Real processes audit synthetic code while some of them are killed. Afterwards nothing may be missing or there twice.</summary>
internal static class FailoverTest
{
    public static async Task<FailoverResult> RunAsync(string connection, string directory, int workers, int audits, int kills, TimeSpan lease, CancellationToken ct)
    {
        var source = Path.Combine(directory, "sources");
        await SyntheticRepository.CreateAsync("orders-api", source, ct);
        await using var services = LoadDatabase.CreateServices(connection);
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(ct);
        }

        await BackgroundExtensions.ProvisionSchedulerAsync(connection, ct);
        // One source under many names: audits of the same repository would wait for each other.
        var settings = Work.Settings(WorkspaceId.Parse("load"), Enumerable.Range(0, audits).Select(index => ($"orders-{index}", source)));
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISettingsStore>().ApplyAsync(settings, ct);
        }

        var living = new List<WorkerHost>();
        var lost = new List<string>();
        var number = 0;
        try
        {
            for (var index = 0; index < workers; index++)
            {
                living.Add(StartWorker());
            }

            await Task.WhenAll(living.Select(worker => worker.WaitAsync(ct)));
            var started = Stopwatch.GetTimestamp();
            foreach (var repository in settings.Repositories)
            {
                await Work.StartAsync(services, settings, repository.Id, $"load/{repository.Id}", ct);
            }

            while (await CountOpenAsync(ct) > 0)
            {
                if (lost.Count < kills && await FindBusyAsync(ct) is { } busy)
                {
                    await busy.KillAsync(ct);
                    lost.Add(busy.Name);
                    living.Remove(busy);
                    await busy.DisposeAsync();
                    // As an orchestrator does it.
                    living.Add(StartWorker());
                }

                await Task.Delay(100, ct);
            }

            var seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
            return await JudgeAsync(seconds);
        }
        finally
        {
            foreach (var worker in living)
            {
                await worker.DisposeAsync();
            }
        }

        // The evidence is common, the copy of the sources belongs to each process.
        WorkerHost StartWorker() => WorkerHost.Start(connection, new Dictionary<string, string>
        {
            ["Queue__Workers"] = "2",
            ["Queue__AgentLimit"] = "64",
            ["Agents__Limits__fake__MaxConcurrent"] = "64",
            ["Queue__Lease"] = lease.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
            ["Queue__PollDelay"] = "00:00:00.200",
            ["Sources__LocalRoots__0"] = directory,
            ["Sources__CacheDirectory"] = Path.Combine(directory, $"cache-{number++}"),
            ["Artifacts__Directory"] = Path.Combine(directory, "artifacts"),
        });

        async Task<int> CountOpenAsync(CancellationToken token)
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Runs.CountAsync(
                static row => row.Status == RunStatus.Queued || row.Status == RunStatus.Running || row.Status == RunStatus.Deferred, token);
        }

        async Task<WorkerHost?> FindBusyAsync(CancellationToken token)
        {
            await using var scope = services.CreateAsyncScope();
            var owners = await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Tasks
                .Where(static row => row.Status == AuditTaskStatus.Leased && row.Stage == RunStage.Analyze).Select(static row => row.LeaseOwner!).ToListAsync(token);
            return living.FirstOrDefault(worker => owners.Any(owner => owner.StartsWith(worker.Name + "/", StringComparison.Ordinal)));
        }

        async Task<FailoverResult> JudgeAsync(double seconds)
        {
            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
            var violations = new List<string>();
            var runs = await database.Runs.ToListAsync(ct);
            violations.AddRange(runs.Where(static run => run.Status != RunStatus.Succeeded).Select(static run => $"An audit is {run.Status}: {run.StatusReason}"));

            var attempts = (await database.Attempts.ToListAsync(ct)).GroupBy(static row => row.TaskId).Select(static group => group.OrderBy(static row => row.Fencing).ToList()).ToList();
            violations.AddRange(attempts.Where(static item => item.Count(static row => row.Outcome == AuditTaskStatus.Completed) != 1).Select(static item => $"A task has {item.Count(static row => row.Outcome == AuditTaskStatus.Completed)} results."));
            var taken = attempts.SelectMany(static item => item.Zip(item.Skip(1))).Where(static pair => pair.First.Outcome is null).ToList();
            violations.AddRange(taken.Where(pair => !lost.Any(name => pair.First.Worker.StartsWith(name + "/", StringComparison.Ordinal))).Select(static pair => $"A task was taken from the living worker {pair.First.Worker}."));

            // Every name of the source has the same defects, so every audit must have found the same.
            var findings = (await database.Findings.ToListAsync(ct)).GroupBy(static row => row.Repositories[0]).ToDictionary(static group => group.Key, static group => string.Join('|', group.Select(static row => $"{row.Rule} {row.Title}").Order(StringComparer.Ordinal)));
            if (findings.Count != audits || findings.Values.Distinct(StringComparer.Ordinal).Count() != 1)
            {
                violations.Add($"The audits of the same code differ: {string.Join("; ", findings.Select(static item => $"{item.Key}: {item.Value}"))}");
            }

            var reports = await database.Reports.GroupBy(static row => row.RunId).Select(static group => group.Count()).ToListAsync(ct);
            if (reports.Count != audits || reports.Distinct().Count() != 1)
            {
                violations.Add("An audit has no reports, or more than the others.");
            }

            return new FailoverResult(workers, audits, lost.Count, seconds, taken.Count, taken.Select(static pair => (pair.Second.StartedAt - pair.First.StartedAt).TotalSeconds).DefaultIfEmpty().Max(),
                [.. attempts.SelectMany(static item => item).Where(static row => row.Error is not null).Select(static row => row.Error!).Distinct()], violations);
        }
    }
}
