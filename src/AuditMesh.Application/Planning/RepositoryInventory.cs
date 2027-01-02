using System.Text;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Planning;

/// <param name="Path">Path in the repository.</param>
/// <param name="ObjectId">Git id of the content.</param>
/// <param name="Bytes">Size.</param>
/// <param name="Language">Language of the text.</param>
/// <param name="Risk">Order of work, see <see cref="RiskSignals"/>.</param>
public sealed record SourceFile(string Path, string ObjectId, long Bytes, SourceLanguage Language, int Risk);

/// <summary>What is known about a commit without running anything from it.</summary>
public sealed record RepositoryInventory
{
    public required RepositoryId Repository { get; init; }

    public required IReadOnlyList<string> Technologies { get; init; }

    /// <summary>Project files. The directory of each is a component.</summary>
    public required IReadOnlyList<string> Manifests { get; init; }

    /// <summary>Files that say which sources belong together.</summary>
    public IReadOnlyList<ProjectFile> Projects { get; init; } = [];

    public required IReadOnlyList<string> EntryPoints { get; init; }

    public required int Tests { get; init; }

    public required IReadOnlyList<SourceFile> Files { get; init; }

    public required IReadOnlyList<(string Path, FileClass Class)> Skipped { get; init; }

    /// <summary>What the repository offers to others and uses from them.</summary>
    public ContractFacts Contracts { get; init; } = new();
}

/// <summary>Reads one commit and describes it. The same commit and settings always give the same answer.</summary>
public sealed partial class InventoryReader(ISourceStore sources, IYamlDocuments yaml)
{
    /// <summary>Only the descriptions of contracts, for a commit that is not analyzed itself.</summary>
    public async Task<ContractFacts> ReadContractsAsync(
        WorkspaceId workspace, RepositorySettings repository, LimitSettings limits, CommitSha commit, CancellationToken ct)
    {
        var classifier = new FileClassifier(repository, limits);
        List<SourceEntry> entries =
        [
            .. (await sources.ListAsync(workspace, repository, commit, ct)).Where(entry =>
                entry.Kind == SourceEntryKind.File && entry.Size <= MaxManifestBytes && ContractFacts.IsContractFile(entry.Path) && classifier.Classify(entry).Reason != FileClassifier.BySettings),
        ];
        var contracts = new ContractFacts(yaml.ToJson);
        await foreach (var (entry, bytes) in sources.ReadAsync(workspace, repository, entries, ct))
        {
            contracts.Read(entry, Encoding.UTF8.GetString(bytes));
        }

        return contracts;
    }

    private const int MaxManifestBytes = 4 * 1024 * 1024;

    public async Task<RepositoryInventory> ReadAsync(
        WorkspaceId workspace, RepositorySettings repository, LimitSettings limits, CommitSha commit, CancellationToken ct)
    {
        var classifier = new FileClassifier(repository, limits);
        List<(string Path, FileClass Class)> skipped = [];
        List<(SourceEntry Entry, FileClass? Class)> read = [];
        var tests = 0;
        var candidates = 0;
        foreach (var entry in await sources.ListAsync(workspace, repository, commit, ct))
        {
            var file = classifier.Classify(entry);
            tests += file.Language is null && entry.Kind == SourceEntryKind.File && FileClassifier.IsTest(entry.Path) ? 1 : 0;
            if (file.Language is not null && ++candidates > limits.MaxFiles)
            {
                file = new FileClass(null, GapKind.Deferred, $"More than {limits.MaxFiles} source files (limits.maxFiles).");
            }

            if (file.Language is not null)
            {
                read.Add((entry, file));
                continue;
            }

            skipped.Add((entry.Path, file));
            if (entry.Kind == SourceEntryKind.File && entry.Size <= MaxManifestBytes && (IsManifest(entry.Path) || ContractFacts.IsContractFile(entry.Path) || CodeModule.IsProjectFile(entry.Path))
                && file.Reason != FileClassifier.BySettings)
            {
                read.Add((entry, null));
            }
        }

        SortedSet<string> technologies = new(StringComparer.Ordinal);
        List<string> manifests = [];
        List<ProjectFile> projects = [];
        List<string> entryPoints = [];
        List<SourceFile> files = [];
        var contracts = new ContractFacts(yaml.ToJson);
        var index = 0;
        await foreach (var (entry, bytes) in sources.ReadAsync(workspace, repository, [.. read.Select(static item => item.Entry)], ct))
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (read[index++].Class is not { } file)
            {
                contracts.Read(entry, text);
                if (CodeModule.IsProjectFile(entry.Path))
                {
                    projects.Add(new ProjectFile(entry.Path, entry.ObjectId, text.TrimStart('\uFEFF')));
                }

                if (IsManifest(entry.Path))
                {
                    manifests.Add(entry.Path);
                    Describe(entry.Path, text, technologies);
                }

                continue;
            }

            file = FileClassifier.CheckContent(file, bytes);
            if (file.Language is not { } language)
            {
                skipped.Add((entry.Path, file));
                continue;
            }

            technologies.Add(language == SourceLanguage.CSharp ? "csharp" : "typescript");
            var isEntryPoint = IsEntryPoint(entry.Path, text);
            if (isEntryPoint)
            {
                entryPoints.Add(entry.Path);
            }

            contracts.Read(entry, text);
            files.Add(new SourceFile(entry.Path, entry.ObjectId, entry.Size, language, RiskSignals.Score(text, language, isEntryPoint)));
        }

        return new RepositoryInventory
        {
            Repository = repository.Id,
            Technologies = [.. technologies],
            Manifests = manifests,
            Projects = projects,
            EntryPoints = entryPoints,
            Tests = tests,
            Files = files,
            Contracts = contracts,
            Skipped = [.. skipped.OrderBy(static item => item.Path, StringComparer.Ordinal)],
        };
    }

    /// <summary>Only names are looked for. The files are not evaluated: a project file is a program.</summary>
    private static void Describe(string path, string text, SortedSet<string> technologies)
    {
        technologies.Add(Path.GetExtension(path) switch
        {
            ".csproj" or ".props" => "dotnet",
            ".proto" => "grpc",
            _ when path.EndsWith("package.json", StringComparison.Ordinal) => "npm",
            _ => "docker",
        });
        foreach (var (mark, name) in ((string, string)[])[
            ("Microsoft.NET.Sdk.Web", "aspnetcore"), ("EntityFrameworkCore", "entity-framework"), ("Confluent.Kafka", "kafka"), ("\"kafkajs\"", "kafka"),
            ("Grpc.AspNetCore", "grpc"), ("\"react\"", "react"), ("\"next\"", "nextjs")])
        {
            if (text.Contains(mark, StringComparison.Ordinal))
            {
                technologies.Add(name);
            }
        }
    }

    private static bool IsManifest(string path) => Manifest().IsMatch(path);

    private static bool IsEntryPoint(string path, string text) => EntryPath().IsMatch(path) || EntryText().IsMatch(text);

    [GeneratedRegex(@"\.csproj\z|(\A|/)(Directory\.(Build|Packages)\.props|package\.json|Dockerfile)\z|\.proto\z", RegexOptions.NonBacktracking)]
    private static partial Regex Manifest();

    [GeneratedRegex(@"(\A|/)(Program\.cs|(page|route|layout|middleware|proxy)\.[jt]sx?|(main|index|server)\.[cm]?[jt]sx?)\z", RegexOptions.NonBacktracking)]
    private static partial Regex EntryPath();

    [GeneratedRegex(@"\[(ApiController|Http(Get|Post|Put|Delete|Patch))\b|\.Map(Get|Post|Put|Delete|Patch|GrpcService)\s*[(<]|:\s*BackgroundService\b", RegexOptions.NonBacktracking)]
    private static partial Regex EntryText();
}

/// <summary>
/// Words that often stand near serious defects. They decide what is looked at first and never what is skipped: a missing lock has no
/// word of its own.
/// </summary>
public static partial class RiskSignals
{
    public static int Score(string text, SourceLanguage language, bool isEntryPoint) =>
        (isEntryPoint ? 20 : 0) + (10 * (language == SourceLanguage.CSharp ? CSharp() : TypeScript())
            .EnumerateMatches(text).CountDistinct(text));

    private static int CountDistinct(this Regex.ValueMatchEnumerator matches, string text)
    {
        HashSet<string> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (var match in matches)
        {
            found.Add(text.Substring(match.Index, match.Length));
        }

        return Math.Min(found.Count, 10);
    }

    [GeneratedRegex(
        @"\b(lock|Interlocked|SemaphoreSlim|Thread|Task\.Run|BeginTransaction\w*|SaveChanges\w*|ExecuteSql\w*|FromSql\w*|CommandText|Retry\w*|"
        + @"HttpClient|Process|Authorize\w*|AllowAnonymous|Password\w*|Token\w*|Decimal|Deserialize\w*|CancellationToken\.None|static)\b",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase)]
    private static partial Regex CSharp();

    [GeneratedRegex(
        @"\b(innerHTML|dangerouslySetInnerHTML|localStorage|sessionStorage|document\.cookie|eval|fetch|axios|useEffect|setTimeout|setInterval|"
        + @"Promise\.\w+|await|JSON\.parse|process\.env|as any|token\w*)\b",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase)]
    private static partial Regex TypeScript();
}
