using System.Text.Json.Nodes;
using Levante.AuditMesh.Tests.Deployment;

[assembly: AssemblyFixture(typeof(Images))]
// Every test starts containers with limits of their own. Together they need more than a small machine has.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace Levante.AuditMesh.Tests.Deployment;

/// <summary>
/// Two versions made from the same source, built like an operator builds them. With a release the new version comes from its files:
/// then exactly what would be published is installed.
/// </summary>
public sealed class Images : IAsyncLifetime
{
    public const string Old = "0.0.1-test";

    /// <summary>The directory made by <c>build/release.sh</c>. Null: there is none.</summary>
    public static string? Release { get; } = Environment.GetEnvironmentVariable("AUDITMESH_TEST_RELEASE") is { Length: > 0 } path ? Path.GetFullPath(path) : null;

    /// <summary>The directory of an earlier release, with its own files and its own schema. Null: an upgrade from it is not tested.</summary>
    public static string? Previous { get; } = Environment.GetEnvironmentVariable("AUDITMESH_TEST_PREVIOUS") is { Length: > 0 } path ? Path.GetFullPath(path) : null;

    public static string New { get; } = Release is null ? "0.0.2-test" : VersionOf(Release);

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var version in Release is null ? (string[])[Old, New] : [Old])
        {
            (await Installation.ExecuteAsync(Path.Combine(Installation.Root, "deploy", "build.sh"), Installation.Root, ct, version)).Succeeded();
        }

        if (Release is not null)
        {
            await LoadAsync(Release, ct);
        }
    }

    public static string VersionOf(string release) => (string)Manifest(release)["version"]!;

    public static async Task LoadAsync(string release, CancellationToken ct)
    {
        foreach (var image in Manifest(release)["images"]!.AsArray())
        {
            (await Installation.ExecuteAsync("docker", release, ct, "load", "--quiet", "--input", (string)image!["archive"]!)).Succeeded();
        }
    }

    /// <summary>Copies what an operator gets besides the images. Files of an installation that exist are replaced.</summary>
    /// <param name="target">Directory of the installation.</param>
    /// <param name="release">Null: the files of this source.</param>
    /// <param name="ct">Cancellation.</param>
    public static async Task UnpackAsync(string target, string? release, CancellationToken ct)
    {
        if (release is not null)
        {
            (await Installation.ExecuteAsync("tar", target, ct, "-xzf", Path.Combine(release, (string)Manifest(release)["bundle"]!), "--strip-components", "1")).Succeeded();
            return;
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Installation.Root, "deploy")))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static JsonNode Manifest(string release) => JsonNode.Parse(File.ReadAllText(Path.Combine(release, "release.json")))!;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
