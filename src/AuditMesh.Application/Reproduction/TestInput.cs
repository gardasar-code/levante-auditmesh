using System.Text;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Reproduction;

/// <summary>What a sandbox gets: the committed files as they are, and one test. Links and submodules are not followed.</summary>
internal static class TestInput
{
    /// <summary>The executor has its own limit.</summary>
    private const long MaxBytes = 48 * 1024 * 1024;

    private const int MaxFiles = 19_000;

    /// <param name="sources">Where the files are.</param>
    /// <param name="workspace">Workspace of the repository.</param>
    /// <param name="repository">Its settings.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="path">Place of the test.</param>
    /// <param name="code">The test.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The files, or the reason why the test cannot run.</returns>
    public static async Task<(IReadOnlyList<TestFile> Files, string? Problem)> ReadAsync(
        ISourceStore sources, WorkspaceId workspace, RepositorySettings repository, CommitSha commit, string path, string code, CancellationToken ct)
    {
        var entries = await sources.ListAsync(workspace, repository, commit, ct);
        if (entries.Any(entry => entry.Path == path || entry.Path.StartsWith($"{path}/", StringComparison.Ordinal)))
        {
            return ([], "The repository already has a file with the name of the test.");
        }

        if (entries.Count > MaxFiles || entries.Sum(static entry => entry.Size) > MaxBytes)
        {
            return ([], "The repository is too large for a test run.");
        }

        List<TestFile> files = [new("test.txt", Encoding.UTF8.GetBytes(path)), new(PathOf(path), Encoding.UTF8.GetBytes(code))];
        await foreach (var (entry, bytes) in sources.ReadAsync(workspace, repository, [.. entries.Where(static entry => entry.Kind == SourceEntryKind.File)], ct))
        {
            files.Add(new(PathOf(entry.Path), bytes));
        }

        return (files, null);
    }

    /// <summary>Where a file of the repository lies in the sandbox.</summary>
    public static string PathOf(string path) => $"repository/{path}";
}
