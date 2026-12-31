using System.Text;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Semantics;

public interface ICodeFactsStore
{
    /// <returns>The stored facts for the same input. Null when it was never analyzed.</returns>
    Task<string?> FindAsync(WorkspaceId workspace, RepositoryId repository, string inputHash, CancellationToken ct);

    Task AddAsync(IReadOnlyList<CodeFactsReference> references, CancellationToken ct);

    Task<IReadOnlyList<CodeFactsReference>> ListAsync(Guid runId, CancellationToken ct);
}

public sealed record SemanticOptions
{
    /// <summary>Recipe of the executor that describes TypeScript and JavaScript. Null: there are no facts about them.</summary>
    public string? TypeScriptRecipe { get; init; }

    public int MaxModuleFiles { get; init; } = 3000;

    public int MaxModuleMb { get; init; } = 24;

    /// <summary>For one module.</summary>
    public int TimeoutSeconds { get; init; } = 120;

    /// <summary>For all modules of a repository.</summary>
    public int RepositoryTimeoutSeconds { get; init; } = 600;

    public IEnumerable<string> Validate()
    {
        if (TypeScriptRecipe is { } recipe && string.IsNullOrWhiteSpace(recipe))
        {
            yield return "Semantics: TypeScriptRecipe is empty.";
        }

        if (MaxModuleFiles is < 1 or > 15_000 || MaxModuleMb is < 1 or > 48)
        {
            yield return "Semantics: MaxModuleFiles has to be between 1 and 15000, MaxModuleMb between 1 and 48.";
        }

        if (TimeoutSeconds is < 1 or > 600 || RepositoryTimeoutSeconds is < 1 or > 3600)
        {
            yield return "Semantics: TimeoutSeconds has to be between 1 and 600, RepositoryTimeoutSeconds between 1 and 3600.";
        }
    }
}

/// <summary>Facts of one repository, ready to be stored together with the plan.</summary>
public sealed record CodeIndex(IReadOnlyList<CodeFactsReference> References, IReadOnlyList<EvidenceArtifact> Artifacts, IReadOnlyList<CoverageGap> Gaps);

/// <summary>
/// Lets analyzers describe the modules of a snapshot. Unchanged modules are not analyzed again. Facts help an agent and are never
/// required: what cannot be described is still analyzed, and the gap is named.
/// </summary>
public sealed class CodeIndexer(
    ISourceStore sources, ICodeFactsStore store, IArtifactFiles files, ArtifactService artifacts, IEnumerable<ICodeAnalyzer> analyzers, SemanticOptions options,
    TimeProvider time)
{
    public async Task<CodeIndex> IndexAsync(AuditRun run, RepositorySettings repository, RepositoryInventory inventory, CancellationToken ct)
    {
        List<CodeFactsReference> references = [];
        List<EvidenceArtifact> stored = [];
        Dictionary<string, List<string>> missing = new(StringComparer.Ordinal);
        Dictionary<SourceLanguage, (string? Tool, string? Problem)> tools = [];
        var started = time.GetTimestamp();
        foreach (var module in CodeModule.Split(inventory.Files, inventory.Projects))
        {
            var analyzer = analyzers.First(item => item.Language == module.Language);
            if (!tools.TryGetValue(module.Language, out var tool))
            {
                tools.Add(module.Language, tool = await analyzer.DescribeAsync(ct));
            }

            if (tool.Tool is not { } name)
            {
                Miss(tool.Problem!, module.Files.Select(static file => file.Path));
                continue;
            }

            var hash = module.Hash(name);
            // The file can be gone after its retention.
            var facts = await store.FindAsync(run.Workspace, repository.Id, hash, ct) is { } sha256
                ? CodeFacts.Read(await files.ReadAsync(run.Workspace, sha256, ct), sha256)
                : null;
            if (facts is null && time.GetElapsedTime(started).TotalSeconds > options.RepositoryTimeoutSeconds)
            {
                Miss("There was no time left to analyze the module.", module.Files.Select(static file => file.Path));
                continue;
            }

            if (facts is null)
            {
                switch (await AnalyzeAsync(run.Workspace, repository, module, analyzer, ct))
                {
                    case AnalyzerAnswer.Facts answer:
                        var ids = module.Files.ToDictionary(static file => file.Path, static file => file.ObjectId, StringComparer.Ordinal);
                        facts = new CodeFacts
                        {
                            SchemaVersion = CodeFacts.CurrentVersion,
                            Repository = repository.Id,
                            Module = module.Path,
                            Tool = name,
                            Files = [.. answer.Files.Where(file => ids.ContainsKey(file.Path)).OrderBy(static file => file.Path, StringComparer.Ordinal).Select(file => file with { ObjectId = ids[file.Path] })],
                        };
                        break;
                    case AnalyzerAnswer.Unavailable unavailable:
                        Miss(unavailable.Reason, module.Files.Select(static file => file.Path));
                        continue;
                    default:
                        throw new InvalidOperationException("Unknown answer.");
                }
            }

            // Saved again also when it is known: the retention counts from the last run that uses it.
            var artifact = await artifacts.SaveAsync(run.Workspace, [repository.Id], CodeFacts.MediaType, Sensitivity.Source, facts.Write(), ct);
            stored.Add(artifact);
            references.Add(new CodeFactsReference
            {
                RunId = run.Id,
                Workspace = run.Workspace,
                Repository = repository.Id,
                Module = module.Path,
                Language = module.Language.ToString(),
                InputHash = hash,
                Sha256 = artifact.Sha256,
            });
            Miss("The compiler cannot read the file.", facts.Files.Where(static file => file.BrokenLine is not null).Select(static file => file.Path));
            Miss("The analyzer did not answer about the file.", module.Files.Select(static file => file.Path).Except(facts.Files.Select(static file => file.Path), StringComparer.Ordinal));
        }

        return new CodeIndex(
            references,
            [.. stored.DistinctBy(static item => item.Sha256)],
            [.. missing.OrderBy(static item => item.Key, StringComparer.Ordinal).Select(item => new CoverageGap
            {
                RunId = run.Id,
                Repository = repository.Id,
                Kind = GapKind.WithoutFacts,
                Reason = item.Key,
                Files = item.Value.Count,
                Examples = [.. item.Value.Order(StringComparer.Ordinal).Take(CoverageGap.MaxExamples)],
            })]);

        void Miss(string reason, IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                if (!missing.TryGetValue(reason, out var list))
                {
                    missing.Add(reason, list = []);
                }

                list.Add(path);
            }
        }
    }

    private async Task<AnalyzerAnswer> AnalyzeAsync(WorkspaceId workspace, RepositorySettings repository, CodeModule module, ICodeAnalyzer analyzer, CancellationToken ct)
    {
        List<SourceFile> wanted = [.. module.Files, .. module.References];
        if (wanted.Count > options.MaxModuleFiles || wanted.Sum(static file => file.Bytes) > options.MaxModuleMb * 1024L * 1024)
        {
            return new AnalyzerAnswer.Unavailable("The module with its references is too large to analyze.");
        }

        List<AnalyzerFile> input = [.. module.Projects.Select(static file => new AnalyzerFile(file.Path, file.Text, Subject: false))];
        var index = 0;
        await foreach (var (entry, bytes) in sources.ReadAsync(workspace, repository, [.. wanted.Select(static file => new SourceEntry(file.Path, SourceEntryKind.File, file.ObjectId, file.Bytes))], ct))
        {
            input.Add(new AnalyzerFile(entry.Path, Encoding.UTF8.GetString(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes), Subject: index++ < module.Files.Count));
        }

        var timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            // A compiler looks at the token only now and then. Nobody waits for it longer.
            return await analyzer.AnalyzeAsync(input, limit.Token).WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AnalyzerAnswer.Unavailable("The analysis of the module took too long.");
        }
    }
}
