using Levante.AuditMesh.Tests.Deployment;

[assembly: AssemblyFixture(typeof(Images))]
// Every test starts containers with limits of their own. Together they need more than a small machine has.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace Levante.AuditMesh.Tests.Deployment;

/// <summary>Two versions made from the same source, built like an operator builds them.</summary>
public sealed class Images : IAsyncLifetime
{
    public const string Old = "0.0.1-test";
    public const string New = "0.0.2-test";

    public async ValueTask InitializeAsync()
    {
        foreach (var version in (string[])[Old, New])
        {
            (await Installation.ExecuteAsync(Path.Combine(Installation.Root, "deploy", "build.sh"), Installation.Root, TestContext.Current.CancellationToken, version)).Succeeded();
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
