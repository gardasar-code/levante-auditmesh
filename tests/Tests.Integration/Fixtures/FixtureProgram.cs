using System.Collections.Concurrent;
using Levante.AuditMesh.Tests.Fixtures;

namespace Levante.AuditMesh.Tests.Integration.Fixtures;

/// <summary>
/// Builds and runs the synthetic repositories. This belongs to the tests only: an analyzed repository is never built outside a
/// sandbox.
/// </summary>
internal static class FixtureProgram
{
    public static readonly string[] Quiet = ["-c", "Release", "--nologo", "-v", "q", "-nodeReuse:false"];

    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> ApiRuns = new(StringComparer.Ordinal);

    /// <summary>Runs the code of the API: what it returns, how it counts and whether an export can be stopped.</summary>
    private const string ApiProbe = """
        using System.Text.Json;
        using Orders.Api;

        var store = new OrderStore();
        Console.WriteLine("order=" + JsonSerializer.Serialize(store.All.Last(), JsonSerializerOptions.Web));
        Console.WriteLine("stock=" + Race(() => new StockCounter().TryTake));
        Console.WriteLine("reservation=" + Race(() => new ReservationCounter().TryReserve));
        await store.WarmUpAsync();
        try
        {
            await new OrderExporter(store).ExportAsync(new CancellationToken(canceled: true));
            Console.WriteLine("export=finished");
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("export=stopped");
        }

        static string Race(Func<Func<bool>> create)
        {
            for (var round = 0; round < 20_000; round++)
            {
                var take = create();
                var taken = 0;
                Parallel.For(0, 4, _ => { if (take()) { Interlocked.Increment(ref taken); } });
                if (taken > 1)
                {
                    return "sold twice";
                }
            }

            return "sold once";
        }
        """;

    /// <summary>Every commit is built once per test run.</summary>
    public static Task<string> RunApiAsync(string commit) =>
        ApiRuns.GetOrAdd(commit, static key => new Lazy<Task<string>>(() => BuildAndRunApiAsync(key))).Value;

    private static async Task<string> BuildAndRunApiAsync(string commit)
    {
        using var directory = new TemporaryDirectory();
        var ct = TestContext.Current.CancellationToken;
        var source = await CheckoutAsync(directory, "orders-api", commit, ct);
        var probe = Directory.CreateDirectory(Path.Combine(source, "src", "Probe")).FullName;
        await File.WriteAllTextAsync(Path.Combine(probe, "Probe.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <Compile Include="../Orders.Api/*.cs" Exclude="../Orders.Api/Program.cs" />
                <ProjectReference Include="../Orders.Contracts/Orders.Contracts.csproj" />
              </ItemGroup>
            </Project>
            """, ct);
        await File.WriteAllTextAsync(Path.Combine(probe, "Program.cs"), ApiProbe, ct);

        (await Command.RunAsync("dotnet", source, ct, ["build", "src/Orders.Api", .. Quiet])).Succeeded();
        (await Command.RunAsync("dotnet", source, ct, ["build", "src/Probe", "-o", directory.Combine("probe"), .. Quiet])).Succeeded();
        return (await Command.RunAsync("dotnet", source, ct, directory.Combine("probe", "Probe.dll"))).Succeeded();
    }

    public static Task<string> RunWebAsync(string commit, string script) => RunWebAsync("orders-web", commit, script);

    public static async Task<string> RunWebAsync(string repository, string commit, string script)
    {
        using var directory = new TemporaryDirectory();
        var ct = TestContext.Current.CancellationToken;
        var source = await CheckoutAsync(directory, repository, commit, ct);
        await File.WriteAllTextAsync(Path.Combine(source, "probe.mjs"), script, ct);
        return (await Command.RunAsync("node", source, ct, "--no-warnings", "probe.mjs")).Succeeded();
    }

    public static async Task<string> CheckoutAsync(TemporaryDirectory directory, string repository, string commit, CancellationToken ct)
    {
        var origin = directory.Combine("git", repository + "-" + commit);
        var commits = await SyntheticRepository.CreateAsync(repository, origin, ct);
        var target = directory.Combine("source", repository + "-" + commit);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await SyntheticRepository.CheckoutAsync(origin, commits[commit], target, ct);
        return target;
    }
}
