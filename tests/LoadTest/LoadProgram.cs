using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Levante.AuditMesh.LoadTest;

internal static class LoadProgram
{
    private const string Usage = """
        Measures the queue and kills real processes. Needs Docker for a database that is thrown away. No agent and no other server is called.

          run [--output <file>]
        """;

    public static async Task<int> Main(string[] args)
    {
        if (args is not (["run"] or ["run", "--output", _]))
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };
        var directory = Directory.CreateTempSubdirectory("auditmesh-load-");
        try
        {
            await using var database = await LoadDatabase.StartAsync(stop.Token);
            var work = TimeSpan.FromMilliseconds(200);
            var queue = new List<QueueResult>();
            foreach (var slots in (int[])[1, 4, 16, 32, 64])
            {
                queue.Add(await QueueBenchmark.RunAsync(await database.CreateAsync(stop.Token), slots, runs: Math.Max(2, slots / 2), units: 20, work, stop.Token));
                Console.WriteLine($"{slots} slots: {queue[^1].TasksPerSecond:0.0} tasks per second");
            }

            var failover = new List<FailoverResult>();
            foreach (var (workers, kills) in ((int, int)[])[(1, 0), (2, 0), (4, 0), (4, 6)])
            {
                var own = directory.CreateSubdirectory($"{workers}-{kills}");
                failover.Add(await FailoverTest.RunAsync(await database.CreateAsync(stop.Token), own.FullName, workers, audits: 24, kills, TimeSpan.FromSeconds(15), stop.Token));
                Console.WriteLine($"{workers} processes, {kills} killed: {failover[^1].Seconds:0.0} s, {failover[^1].Violations.Count} violations");
                failover[^1].Errors.ToList().ForEach(Console.WriteLine);
            }

            var report = Write(work, queue, failover);
            Console.WriteLine(report);
            if (args is [_, _, var file])
            {
                await File.WriteAllTextAsync(file, report, stop.Token);
            }

            return failover.Any(static item => item.Violations.Count > 0) || queue.Any(static item => item.Repeated > 0) ? 2 : 0;
        }
        finally
        {
            foreach (var file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.Attributes = FileAttributes.Normal;
            }

            directory.Delete(recursive: true);
        }
    }

    private static string Write(TimeSpan work, IReadOnlyList<QueueResult> queue, IReadOnlyList<FailoverResult> failover)
    {
        var text = new StringBuilder();
        var version = typeof(LoadProgram).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Line($"AuditMesh {version}, {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC.");
        Line($"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, {Environment.ProcessorCount} processors, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1_000_000_000} GB of memory, {RuntimeInformation.FrameworkDescription}, {LoadDatabase.Image} in Docker on the same machine.");
        Line($"");
        Line($"Queue, every task waits {work.TotalMilliseconds:0} ms:");
        Line($"");
        Line($"| Slots | Tasks | Tasks per second | Time spent on work | Claim, 50 % | Claim, 95 % | Executed twice |");
        Line($"|---|---|---|---|---|---|---|");
        foreach (var item in queue)
        {
            Line($"| {item.Slots} | {item.Tasks} | {item.TasksPerSecond:0.0} | {item.Efficiency * 100:0} % | {item.ClaimP50:0.0} ms | {item.ClaimP95:0.0} ms | {item.Repeated} |");
        }

        Line($"");
        Line($"Processes, two tasks each, audits of synthetic code with the fake agent, a lease of 15 s:");
        Line($"");
        Line($"| Processes | Killed | Audits | Seconds | Tasks begun again | Longest takeover | Violations |");
        Line($"|---|---|---|---|---|---|---|");
        foreach (var item in failover)
        {
            Line($"| {item.Workers} | {item.Kills} | {item.Audits} | {item.Seconds:0.0} | {item.Taken} | {item.LongestTakeover:0.0} s | {(item.Violations.Count == 0 ? "none" : string.Join(' ', item.Violations))} |");
        }

        return text.ToString();

        void Line(FormattableString line) => text.AppendLine(line.ToString(CultureInfo.InvariantCulture));
    }
}
