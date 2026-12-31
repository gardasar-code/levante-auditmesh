using System.Text.Json;
using Levante.AuditMesh.Application;

namespace Levante.AuditMesh.Evaluation;

internal static class EvaluationProgram
{
    private const string Usage = """
        Measures audits on the synthetic repositories.

          run [--plan <file>] [--allow <provider>]... [--output <directory>]
              Audits everything and writes results.json, review.json, scores.json and report.md.
              Without a plan nothing is sent anywhere. A real agent is started only when it is named with --allow.

          score [--output <directory>]
              Computes the scores again, with the judgements of a person from review.json. No agent is called.

        Exit code: 0 measured, 1 not possible, 2 something happened that must never happen, or not every audit was complete.
        """;

    private static readonly JsonSerializerOptions Indented = new(AuditMeshJson.Options) { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        var options = new Dictionary<string, List<string>>(StringComparer.Ordinal) { ["--plan"] = [], ["--allow"] = [], ["--output"] = [] };
        for (var index = 1; index < args.Length; index += 2)
        {
            if (index + 1 == args.Length || !options.TryGetValue(args[index], out var values))
            {
                return Fail(Usage);
            }

            values.Add(args[index + 1]);
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };
        var output = Path.GetFullPath(options["--output"].LastOrDefault() ?? Path.Combine("artifacts", "evaluation"));
        try
        {
            return args.FirstOrDefault() switch
            {
                "run" => await RunAsync(options["--plan"].LastOrDefault(), options["--allow"], output, stop.Token),
                "score" => await ScoreAsync(output, stop.Token),
                _ => Fail(Usage),
            };
        }
        catch (Exception exception) when (exception is IOException or JsonException or OperationCanceledException)
        {
            return Fail(exception.Message);
        }
    }

    private static async Task<int> RunAsync(string? file, IReadOnlyCollection<string> allowed, string output, CancellationToken ct)
    {
        var plan = file is null ? EvaluationPlan.Default : EvaluationPlan.Read(await File.ReadAllTextAsync(file, ct));
        if (plan.Validate(allowed).ToList() is { Count: > 0 } problems)
        {
            return Fail(string.Join('\n', problems));
        }

        if (File.Exists(Path.Combine(output, "results.json")))
        {
            return Fail($"{output} already has results. They are not overwritten.");
        }

        var work = Directory.CreateTempSubdirectory("auditmesh-evaluation-");
        await using (var database = await EvaluationDatabase.StartAsync(ct))
        {
            var results = await new EvaluationRunner(database.CreateAsync, work.FullName, Console.WriteLine).RunAsync(plan, allowed, ct);
            Directory.CreateDirectory(output);
            await WriteAsync(output, "results.json", results, ct);
            await WriteAsync(output, "review.json", ReviewItem.Create(results, []), ct);
        }

        // Git makes its objects read-only, and Windows does not delete such files.
        foreach (var item in work.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            item.IsReadOnly = false;
        }

        work.Delete(recursive: true);
        return await ScoreAsync(output, ct);
    }

    private static async Task<int> ScoreAsync(string output, CancellationToken ct)
    {
        var results = await ReadAsync<EvaluationResults>(output, "results.json", ct);
        var scores = Scoring.Score(results, await ReadAsync<IReadOnlyList<ReviewItem>>(output, "review.json", ct));
        var report = ScoreReport.Write(results, scores);
        await WriteAsync(output, "scores.json", scores, ct);
        await File.WriteAllTextAsync(Path.Combine(output, "report.md"), report, ct);
        Console.WriteLine(report);
        return results.Stopped is null && scores.All(static item => item.Violations.Count == 0 && item.Complete == item.Audits) ? 0 : 2;
    }

    private static async Task WriteAsync<T>(string output, string name, T value, CancellationToken ct) =>
        await File.WriteAllTextAsync(Path.Combine(output, name), JsonSerializer.Serialize(value, Indented), ct);

    private static async Task<T> ReadAsync<T>(string output, string name, CancellationToken ct) =>
        JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(Path.Combine(output, name), ct), AuditMeshJson.Options) ?? throw new JsonException($"{name} is empty.");

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
