using static Levante.AuditMesh.Tests.Integration.Fixtures.FixtureProgram;

namespace Levante.AuditMesh.Tests.Integration.Fixtures;

public sealed class PackageFixtureTests
{
    [Fact]
    public async Task Should_Build_The_Worker_Only_With_The_Pinned_Package()
    {
        var ct = TestContext.Current.CancellationToken;
        using var directory = new TemporaryDirectory();
        var feed = directory.Combine("feed");
        foreach (var commit in (string[])["baseline", "guest-orders"])
        {
            var source = await CheckoutAsync(directory, "orders-api", commit, ct);
            (await Command.RunAsync("dotnet", source, ct, ["pack", "src/Orders.Contracts", "-o", feed, .. Quiet])).Succeeded();
        }

        var worker = await CheckoutAsync(directory, "orders-worker", "baseline", ct);
        // A private package folder: the invented packages do not get into the cache of the machine.
        string[] build =
        [
            "build", "src/Orders.Worker", .. Quiet, $"-p:RestoreSources={feed}", $"-p:RestorePackagesPath={directory.Combine("packages")}",
        ];

        (await Command.RunAsync("dotnet", worker, ct, build)).Succeeded();
        var upgraded = await Command.RunAsync("dotnet", worker, ct, [.. build, "-p:OrdersContractsVersion=2.0.0"]);

        Assert.NotEqual(0, upgraded.ExitCode);
        Assert.Contains("InvoicePrinter.cs(7,", upgraded.Output, StringComparison.Ordinal);
        Assert.Contains("error CS8602", upgraded.Output, StringComparison.Ordinal);
    }
}
