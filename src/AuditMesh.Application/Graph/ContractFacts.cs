using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Graph;

/// <param name="Type">Kind of the package.</param>
/// <param name="Name">Id of the package.</param>
/// <param name="Version">As written, with variables resolved. Null when it cannot be told.</param>
/// <param name="Path">The project file.</param>
/// <param name="Line">Line in it.</param>
public sealed record PackageFact(ContractType Type, string Name, string? Version, string Path, int Line);

/// <param name="Method">HTTP method in upper case.</param>
/// <param name="Route">Path with <c>{}</c> for every parameter.</param>
/// <param name="Path">File.</param>
/// <param name="Line">Line in it.</param>
/// <param name="Described">From a document and not from code.</param>
public sealed record RouteFact(string Method, string Route, string Path, int Line, bool Described = false);

/// <summary>
/// Collects what a repository offers and uses, file by file. Everything is read as text: a project file is never evaluated, so a value that
/// depends on a condition stays unknown.
/// </summary>
/// <param name="yaml">Turns YAML into JSON. It throws a <see cref="FormatException"/>.</param>
public sealed partial class ContractFacts(Func<string, JsonElement>? yaml = null)
{
    private readonly Dictionary<string, XDocument> _projects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _npm = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _locks = new(StringComparer.Ordinal);

    /// <summary>Every file that was read.</summary>
    public Dictionary<string, SourceEntry> Files { get; } = new(StringComparer.Ordinal);

    public List<RouteFact> Routes { get; } = [];

    public List<RouteFact> Calls { get; } = [];

    /// <summary>File → namespaces it declares.</summary>
    public Dictionary<string, string> Namespaces { get; } = new(StringComparer.Ordinal);

    /// <summary>File → namespaces it uses.</summary>
    public Dictionary<string, IReadOnlyList<string>> Usings { get; } = new(StringComparer.Ordinal);

    /// <summary>File → what it imports: a path without the extension, a package, or an alias that starts with <c>@/</c>.</summary>
    public Dictionary<string, IReadOnlyList<string>> Imports { get; } = new(StringComparer.Ordinal);

    /// <summary>Files that could not be read. Their contracts are unknown.</summary>
    public List<string> Unreadable { get; } = [];

    /// <summary>Files that hold contracts and are not source code.</summary>
    public static bool IsContractFile(string path) => ContractFile().IsMatch(path);

    public void Read(SourceEntry entry, string text)
    {
        var path = entry.Path;
        text = text.TrimStart('\uFEFF');
        Files[path] = entry;
        try
        {
            switch (Path.GetExtension(path))
            {
                case ".cs":
                    ReadCSharp(path, text);
                    break;
                case ".csproj" or ".props" or ".targets":
                    _projects[path] = ParseXml(text);
                    break;
                case ".json" or ".avsc":
                    ReadJson(path, text);
                    break;
                case ".yaml" or ".yml":
                    if (!ReadDescription(path, text, yaml?.Invoke(text) ?? throw new FormatException("YAML cannot be read here.")))
                    {
                        Unreadable.Add(path);
                    }

                    break;
                case ".proto":
                    _protos.Read(path, text);
                    break;
                default:
                    if (FileClassifier.LanguageOf(path) == SourceLanguage.TypeScript)
                    {
                        ReadTypeScript(path, text);
                    }

                    break;
            }
        }
        catch (Exception exception) when (exception is XmlException or JsonException or InvalidOperationException or FormatException)
        {
            Unreadable.Add(path);
        }
    }

    /// <summary>Packages made here.</summary>
    public IEnumerable<PackageFact> Offered()
    {
        foreach (var (path, project) in _projects.Where(static item => item.Key.EndsWith(".csproj", StringComparison.Ordinal)))
        {
            var name = Elements(project, "PackageId").FirstOrDefault();
            // The name of the project is the default. It is only a guess when nothing says that a package is made.
            if ((name?.Value ?? (Elements(project, "IsPackable").Any(static item => item.Value.Trim() == "true") ? Path.GetFileNameWithoutExtension(path) : null)) is { } id)
            {
                var version = Property(path, "Version") ?? Property(path, "PackageVersion");
                yield return new PackageFact(ContractType.Nuget, Resolve(path, id) ?? id, version, path, Line(Elements(project, "Version").FirstOrDefault() ?? name));
            }
        }

        foreach (var (path, package) in _npm)
        {
            if (Text(package, "name") is { } name)
            {
                yield return new PackageFact(ContractType.Npm, name, Text(package, "version"), path, 1);
            }
        }
    }

    /// <summary>Packages used here.</summary>
    public IEnumerable<PackageFact> Used()
    {
        foreach (var (path, project) in _projects.Where(static item => !item.Key.EndsWith("Directory.Packages.props", StringComparison.Ordinal)))
        {
            foreach (var reference in Elements(project, "PackageReference"))
            {
                if ((Value(reference, "Include") ?? Value(reference, "Update")) is { } name)
                {
                    var version = Value(reference, "VersionOverride") ?? Value(reference, "Version");
                    yield return new PackageFact(ContractType.Nuget, name, version is null ? CentralVersion(path, name) : Resolve(path, version), path, Line(reference));
                }
            }

            foreach (var (sdk, element) in ((string?, XElement)[])[(Value(project.Root!, "Sdk"), project.Root!), .. Elements(project, "Sdk").Select(static item => (Value(item, "Name"), item))])
            {
                foreach (var part in (sdk ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var name = part.Split('/')[0];
                    yield return new PackageFact(
                        ContractType.MsbuildSdk, name, part.Contains('/', StringComparison.Ordinal) ? part.Split('/')[1] : Value(element, "Version") ?? GlobalSdk(name), path, Line(element));
                }
            }
        }

        foreach (var (path, package) in _npm)
        {
            foreach (var section in (string[])["dependencies", "devDependencies", "peerDependencies"])
            {
                if (package.TryGetProperty(section, out var items) && items.ValueKind == JsonValueKind.Object)
                {
                    foreach (var item in items.EnumerateObject())
                    {
                        yield return new PackageFact(ContractType.Npm, item.Name, LockedVersion(path, item.Name) ?? item.Value.GetString(), path, 1);
                    }
                }
            }
        }
    }

    /// <summary>The project and the projects it refers to.</summary>
    public IReadOnlyList<string> ProjectsAround(string file)
    {
        var start = _projects.Keys.Where(path => path.EndsWith(".csproj", StringComparison.Ordinal) && file.StartsWith(DirectoryOf(path), StringComparison.Ordinal))
            .MaxBy(static path => path.Length);
        List<string> found = start is null ? [] : [start];
        for (var index = 0; index < found.Count; index++)
        {
            foreach (var reference in Elements(_projects[found[index]], "ProjectReference").Select(static item => Value(item, "Include")).OfType<string>())
            {
                var path = Combine(DirectoryOf(found[index]), reference.Replace('\\', '/'));
                if (_projects.ContainsKey(path) && !found.Contains(path))
                {
                    found.Add(path);
                }
            }
        }

        return found;
    }

    /// <returns>Files that import the file or the package.</returns>
    public IEnumerable<string> ImportersOf(string target)
    {
        var module = IndexFile().Replace(ScriptExtension().Replace(target, string.Empty), string.Empty);
        return Imports.Where(item => item.Value.Any(import => IndexFile().Replace(import, string.Empty) is var name
            && (name == module || name.StartsWith(module + "/", StringComparison.Ordinal) && !Files.ContainsKey(target)
                || (name.StartsWith("@/", StringComparison.Ordinal) && ("/" + module).EndsWith(name[1..], StringComparison.Ordinal)))))
            .Select(static item => item.Key);
    }

    /// <summary>One form for templates of a server and strings of a client. Null when nothing fixed is left of it.</summary>
    public static string? NormalizeRoute(string route)
    {
        // The address of the service comes from the configuration.
        route = BaseAddress().Replace(route, string.Empty);
        route = Parameter().Replace(route.Split('?', '#')[0], "{}").Trim('/').ToLowerInvariant();
        return route.Split('/').Any(static part => part.Length > 0 && part != "{}") ? "/" + route : null;
    }

    public static string DirectoryOf(string path) => path[..(path.LastIndexOf('/') + 1)];

    private static string ModuleOf(string path, string import) =>
        ScriptExtension().Replace(import.StartsWith('.') ? Combine(DirectoryOf(path), import) : import, string.Empty);

    private void ReadCSharp(string path, string text)
    {
        _topics.ReadCSharp(path, text);
        ReadGrpc(path, text);
        if (Namespace().Match(text) is { Success: true } space)
        {
            Namespaces[path] = space.Groups[1].Value;
        }

        Usings[path] = [.. Using().Matches(text).Select(static match => match.Groups[1].Value)];
        foreach (Match match in MinimalRoute().Matches(text))
        {
            AddRoute(Routes, match.Groups[1].Value, match.Groups[2].Value, path, text, match.Index);
        }

        var prefix = ControllerRoute().Match(text) is { Success: true } controller
            ? controller.Groups[1].Value.Replace("[controller]", controller.Groups[2].Value, StringComparison.OrdinalIgnoreCase)
            : null;
        foreach (Match match in ActionRoute().Matches(text))
        {
            var own = match.Groups[2].Value;
            AddRoute(Routes, match.Groups[1].Value, own.StartsWith('/') || prefix is null ? own : $"{prefix}/{own}", path, text, match.Index);
        }
    }

    private void ReadTypeScript(string path, string text)
    {
        _topics.ReadTypeScript(path, text);
        Imports[path] = [.. Import().Matches(text).Select(match => ModuleOf(path, match.Groups[1].Value))];
        foreach (Match match in FetchCall().Matches(text))
        {
            var method = FetchMethod().Match(match.Groups["options"].Value);
            AddRoute(Calls, method.Success ? method.Groups[1].Value : "GET", match.Groups["url"].Value, path, text, match.Index);
        }

        foreach (Match match in ClientCall().Matches(text))
        {
            AddRoute(Calls, match.Groups[1].Value, match.Groups["url"].Value, path, text, match.Index);
        }
    }

    private void ReadJson(string path, string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement.Clone();
        switch (Path.GetFileName(path))
        {
            case "package.json":
                _npm[path] = root;
                break;
            case "package-lock.json" or "global.json":
                _locks[path] = root;
                break;
            default:
                // A version that is not supported must not look like a document without contracts.
                if (IsContractFile(path) && !ReadDescription(path, text, root))
                {
                    Unreadable.Add(path);
                }

                break;
        }
    }

    private static void AddRoute(List<RouteFact> list, string method, string route, string path, string text, int index)
    {
        if (NormalizeRoute(route) is { } normalized)
        {
            list.Add(new RouteFact(method.ToUpperInvariant(), normalized, path, LineAt(text, index)));
        }
    }

    private string? CentralVersion(string path, string name) => Around(path, "Directory.Packages.props")
        .SelectMany(props => Elements(_projects[props], "PackageVersion").Where(item => Value(item, "Include") == name).Select(item => Resolve(props, Value(item, "Version") ?? string.Empty)))
        .FirstOrDefault();

    private string? GlobalSdk(string name) => _locks.TryGetValue("global.json", out var root) && root.TryGetProperty("msbuild-sdks", out var sdks) ? Text(sdks, name) : null;

    private string? LockedVersion(string path, string name) => _locks.TryGetValue(DirectoryOf(path) + "package-lock.json", out var root)
        && root.TryGetProperty("packages", out var packages) && packages.TryGetProperty($"node_modules/{name}", out var item) ? Text(item, "version") : null;

    /// <summary>Replaces <c>$(Name)</c>. Null when a value is not a plain text.</summary>
    private string? Resolve(string path, string value, int depth = 0)
    {
        if (!value.Contains('$', StringComparison.Ordinal))
        {
            return value;
        }

        if (depth > 5)
        {
            return null;
        }

        foreach (Match match in Variable().Matches(value))
        {
            if (Property(path, match.Groups[1].Value, depth + 1) is not { } resolved)
            {
                return null;
            }

            value = value.Replace(match.Value, resolved, StringComparison.Ordinal);
        }

        return value.Contains('$', StringComparison.Ordinal) ? null : value;
    }

    /// <summary>Only a value without a condition, or the default for an empty one. Any other could be replaced at build time.</summary>
    private string? Property(string path, string name, int depth = 0)
    {
        foreach (var file in (IEnumerable<string>)[path, .. Around(path, "Directory.Build.props"), .. Around(path, "Directory.Packages.props")])
        {
            var values = Elements(_projects[file], name).Where(static item => item.Parent?.Name.LocalName == "PropertyGroup").ToList();
            if (values.Count > 0)
            {
                return values.Count == 1 && IsPlain(values[0], name) && IsPlain(values[0].Parent!, name) ? Resolve(file, values[0].Value.Trim(), depth) : null;
            }
        }

        return null;
    }

    private static bool IsPlain(XElement element, string name) =>
        Value(element, "Condition") is not { } condition || condition.Replace(" ", string.Empty, StringComparison.Ordinal) == $"'$({name})'==''";

    /// <summary>MSBuild takes the nearest file above the project.</summary>
    private IEnumerable<string> Around(string path, string name) => _projects.Keys
        .Where(file => file != path && Path.GetFileName(file) == name && path.StartsWith(DirectoryOf(file), StringComparison.Ordinal))
        .OrderByDescending(static file => file.Length).Take(1);

    private static XDocument ParseXml(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    private static IEnumerable<XElement> Elements(XDocument document, string name) => document.Descendants().Where(item => item.Name.LocalName == name);

    private static string? Value(XElement element, string name) =>
        element.Attribute(name)?.Value ?? (name is "Version" or "VersionOverride" ? element.Elements().FirstOrDefault(item => item.Name.LocalName == name)?.Value : null);

    private static int Line(XElement? element) => element is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 1;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Combine(string directory, string relative)
    {
        List<string> parts = [.. directory.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        foreach (var part in relative.Split('/'))
        {
            if (part == ".." && parts.Count > 0)
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part is not ("." or ".." or ""))
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    private const RegexOptions Safe = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
    private const string Url = @"(?:'(?<url>[^'\n]*)'|""(?<url>[^""\n]*)""|`(?<url>[^`\n]*)`)";

    [GeneratedRegex(
        @"(\A|/)(global|package-lock)\.json\z|(\A|/)[^/]*(openapi|swagger|asyncapi)[^/]*\.(json|ya?ml)\z|(\A|/)(openapi|swagger|asyncapi)/[^/]+\.(json|ya?ml)\z"
        + @"|\.proto\z|-value([._-]v[0-9]+)?\.(avsc|json)\z",
        Safe | RegexOptions.IgnoreCase)]
    private static partial Regex ContractFile();

    [GeneratedRegex(@"\$\((\w+)\)", Safe)]
    private static partial Regex Variable();

    [GeneratedRegex(@"\A(https?://[^/]*|\$\{[^}]*\})", Safe)]
    private static partial Regex BaseAddress();

    [GeneratedRegex(@"\$\{[^}]*\}|\{[^}]*\}", Safe)]
    private static partial Regex Parameter();

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", Safe | RegexOptions.Multiline)]
    private static partial Regex Namespace();

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?([\w.]+)\s*;", Safe | RegexOptions.Multiline)]
    private static partial Regex Using();

    [GeneratedRegex(@"\.Map(Get|Post|Put|Delete|Patch)\s*\(\s*""([^""\n]*)""", Safe)]
    private static partial Regex MinimalRoute();

    [GeneratedRegex(@"\[Route\(""([^""\n]*)""\)\][^{]*?\bclass\s+(\w+?)Controller\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ControllerRoute();

    [GeneratedRegex(@"\[Http(Get|Post|Put|Delete|Patch)(?:\(\s*""([^""\n]*)""[^)\n]*\))?\]", Safe)]
    private static partial Regex ActionRoute();

    [GeneratedRegex(@"\b(?:from|import)\s*\(?\s*['""]([^'""\n]+)['""]", Safe)]
    private static partial Regex Import();

    [GeneratedRegex(@"(\.d)?\.[cm]?[jt]sx?\z", Safe)]
    private static partial Regex ScriptExtension();

    [GeneratedRegex(@"/index\z", Safe)]
    private static partial Regex IndexFile();

    [GeneratedRegex(@"\bfetch\s*\(\s*" + Url + @"(?<options>[^;]{0,300})", Safe)]
    private static partial Regex FetchCall();

    [GeneratedRegex(@"\bmethod\s*:\s*['""](\w+)['""]", Safe)]
    private static partial Regex FetchMethod();

    [GeneratedRegex(@"\b\w*(?:axios|api|client|http)\w*\.(get|post|put|delete|patch)\s*(?:<[^>\n]*>)?\(\s*" + Url, Safe | RegexOptions.IgnoreCase)]
    private static partial Regex ClientCall();
}
