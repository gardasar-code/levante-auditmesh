using System.Diagnostics;
using Aspire.Hosting.Testing;
using Levante.AuditMesh.AppHost;

namespace Levante.AuditMesh.Tests.Aspire;

/// <summary>Runs the browser tests of the portal (e2e/) against the topology: real API, queue, database and git, and a fake agent.</summary>
public sealed class PortalTests(TopologyFixture topology)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task Should_Pass_The_Browser_Tests_When_The_Topology_Runs()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Timeout);
        var start = new ProcessStartInfo("node", ["node_modules/@playwright/test/cli.js", "test"])
        {
            WorkingDirectory = TopologyFixture.PortalDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["PORTAL_URL"] = topology.App.GetEndpoint(ResourceNames.Portal, "http").ToString(),
                ["PORTAL_ADMIN_TOKEN"] = await topology.GetTokenAsync(ResourceNames.AccessToken, timeout.Token),
                ["PORTAL_VIEWER_TOKEN"] = await topology.GetTokenAsync(ResourceNames.ViewerToken, timeout.Token),
            },
        };

        using var process = Process.Start(start)!;
        try
        {
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            Assert.True(process.ExitCode == 0, output + await error + await ReadPagesAsync(timeout.Token));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>What the page showed when a test failed: a run in the CI leaves no picture behind.</summary>
    private static async Task<string> ReadPagesAsync(CancellationToken ct)
    {
        var results = Path.Combine(TopologyFixture.PortalDirectory, "test-results");
        var pages = Directory.Exists(results) ? Directory.GetFiles(results, "error-context.md", SearchOption.AllDirectories) : [];
        return string.Concat(await Task.WhenAll(pages.Select(page => File.ReadAllTextAsync(page, ct))));
    }
}
