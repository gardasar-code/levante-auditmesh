using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Planning;

namespace Levante.AuditMesh.Application.Semantics;

/// <summary>A file that says how sources belong together. It is read as text and never evaluated.</summary>
public sealed record ProjectFile(string Path, string ObjectId, string Text);

/// <summary>Files that a compiler looks at together.</summary>
/// <param name="Path">Directory of the project. Empty: the root, or the files that belong to no project.</param>
/// <param name="Language">Language.</param>
/// <param name="Files">Files of the module.</param>
/// <param name="References">Files of the projects it refers to.</param>
/// <param name="Projects">Project files that matter for it.</param>
public sealed partial record CodeModule(
    string Path, SourceLanguage Language, IReadOnlyList<SourceFile> Files, IReadOnlyList<SourceFile> References, IReadOnlyList<ProjectFile> Projects)
{
    public static bool IsProjectFile(string path) => ProjectName().IsMatch(path);

    /// <summary>The same content and the same analyzer always give the same hash.</summary>
    public string Hash(string tool)
    {
        var text = new StringBuilder(tool).Append('\n').Append(Path).Append('\n');
        foreach (var (role, path, id) in Files.Select(static file => ("file", file.Path, file.ObjectId))
            .Concat(References.Select(static file => ("reference", file.Path, file.ObjectId)))
            .Concat(Projects.Select(static file => ("project", file.Path, file.ObjectId)))
            .OrderBy(static item => item.Path, StringComparer.Ordinal))
        {
            text.Append(role).Append('\t').Append(id).Append('\t').Append(path).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Every file belongs to the nearest project above it.</summary>
    public static IReadOnlyList<CodeModule> Split(IReadOnlyList<SourceFile> files, IReadOnlyList<ProjectFile> projects) =>
    [
        .. SplitCSharp([.. files.Where(static file => file.Language == SourceLanguage.CSharp)], projects),
        .. SplitTypeScript([.. files.Where(static file => file.Language == SourceLanguage.TypeScript)], projects),
    ];

    private static IEnumerable<CodeModule> SplitCSharp(IReadOnlyList<SourceFile> files, IReadOnlyList<ProjectFile> projects)
    {
        var own = projects.Where(static file => file.Path.EndsWith(".csproj", StringComparison.Ordinal)).ToLookup(static file => Folder(file.Path));
        var groups = GroupByFolder(files, [.. own.Select(static group => group.Key)]);
        foreach (var (folder, members) in groups)
        {
            // Projects refer to each other in circles only by mistake. Each is taken once.
            HashSet<string> seen = [folder];
            var open = new Queue<string>(seen);
            while (open.TryDequeue(out var current))
            {
                foreach (var reference in own[current].SelectMany(file => Reference().Matches(file.Text).Select(match => Folder(Resolve(current, match.Groups[1].Value)))))
                {
                    if (own.Contains(reference) && seen.Add(reference))
                    {
                        open.Enqueue(reference);
                    }
                }
            }

            yield return new CodeModule(
                folder,
                SourceLanguage.CSharp,
                members,
                [.. seen.Where(item => item != folder).Order(StringComparer.Ordinal).SelectMany(item => groups.GetValueOrDefault(item, []))],
                [.. projects.Where(file => Folder(file.Path) == folder && file.Path.EndsWith(".csproj", StringComparison.Ordinal) || (IsAbove(Folder(file.Path), folder) && file.Path.EndsWith(".props", StringComparison.Ordinal)))]);
        }
    }

    private static IEnumerable<CodeModule> SplitTypeScript(IReadOnlyList<SourceFile> files, IReadOnlyList<ProjectFile> projects)
    {
        var folders = projects.Where(static file => Name(file.Path) == "package.json").Select(static file => Folder(file.Path)).ToHashSet(StringComparer.Ordinal);
        foreach (var (folder, members) in GroupByFolder(files, folders))
        {
            // Settings of the package itself. Those deeper inside belong to tools.
            yield return new CodeModule(folder, SourceLanguage.TypeScript, members, [], [.. projects.Where(file => Folder(file.Path) == folder && Name(file.Path) == "tsconfig.json")]);
        }
    }

    private static SortedDictionary<string, List<SourceFile>> GroupByFolder(IReadOnlyList<SourceFile> files, HashSet<string> folders)
    {
        SortedDictionary<string, List<SourceFile>> groups = new(StringComparer.Ordinal);
        foreach (var file in files.OrderBy(static file => file.Path, StringComparer.Ordinal))
        {
            var folder = Folder(file.Path);
            while (folder.Length > 0 && !folders.Contains(folder))
            {
                folder = Folder(folder);
            }

            if (!groups.TryGetValue(folder, out var members))
            {
                groups.Add(folder, members = []);
            }

            members.Add(file);
        }

        return groups;
    }

    private static bool IsAbove(string folder, string other) => folder.Length == 0 || other == folder || other.StartsWith(folder + "/", StringComparison.Ordinal);

    private static string Folder(string path) => path.LastIndexOf('/') is >= 0 and var end ? path[..end] : string.Empty;

    private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>A path that leaves the repository gives a name no file has.</summary>
    private static string Resolve(string folder, string relative)
    {
        List<string> parts = [.. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        foreach (var part in relative.Replace('\\', '/').Split('/'))
        {
            if (part == ".." && parts.Count > 0)
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part is not ".")
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    [GeneratedRegex(@"\.csproj\z|(\A|/)(Directory\.Build\.props|package\.json|tsconfig\.json)\z", RegexOptions.NonBacktracking)]
    private static partial Regex ProjectName();

    [GeneratedRegex("<ProjectReference\\s[^>]*Include\\s*=\\s*[\"']([^\"'$]+)[\"']", RegexOptions.NonBacktracking)]
    private static partial Regex Reference();
}
