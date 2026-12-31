using Levante.AuditMesh.Application.Sources;

namespace Levante.AuditMesh.Infrastructure.Sources;

/// <summary>Makes sure that a local source and all its git data are inside an allowed directory.</summary>
internal static class LocalSourceGuard
{
    /// <returns>The real path of the git directory.</returns>
    public static string Resolve(string path, IReadOnlyList<string> roots)
    {
        if (!Directory.Exists(path))
        {
            throw Refused("The directory of the source does not exist.");
        }

        var real = RealPath(path);
        if (!roots.Any(root => Directory.Exists(root) && IsInside(real, RealPath(root))))
        {
            throw Refused("The source is outside the allowed directories (Sources:LocalRoots).");
        }

        var git = Path.Combine(real, ".git");
        if (IsLink(git) || File.Exists(git))
        {
            throw Refused("The git data of the source are in another place. Use the main copy of the repository.");
        }

        git = Directory.Exists(git) ? git : real;
        if (!File.Exists(Path.Combine(git, "HEAD")) || !Directory.Exists(Path.Combine(git, "objects")))
        {
            throw Refused("The source is not a git repository.");
        }

        // Any of these makes git read files of another repository.
        var objects = Path.Combine(git, "objects");
        if (File.Exists(Path.Combine(git, "commondir")) || Path.Exists(Path.Combine(objects, "info", "alternates"))
            || ((string[])[git, objects, Path.Combine(objects, "pack"), Path.Combine(objects, "info")])
                .Where(Directory.Exists).SelectMany(Directory.EnumerateFileSystemEntries).Any(IsLink))
        {
            throw Refused("The git data of the source refer to files outside of it.");
        }

        return git;
    }

    /// <summary>The path with every link resolved, not only the last one.</summary>
    internal static string RealPath(string path)
    {
        var result = Path.GetPathRoot(Path.GetFullPath(path))!;
        foreach (var part in Path.GetFullPath(path)[result.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(result, part);
            result = new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true) is { } target ? RealPath(target.FullName) : next;
        }

        return result;
    }

    private static bool IsInside(string path, string root) =>
        path == root || path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    private static SourceException Refused(string message) => new(message, retryable: false);
}
