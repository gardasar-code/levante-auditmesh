using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Graph;

/// <summary>
/// Cuts links into units with files of both sides. Only links that are proven and current are analyzed: for the others the graph itself
/// says what is missing. Repositories are never compared each with each.
/// </summary>
public static class ContractPlanner
{
    private const int MaxDepth = 3;

    /// <summary>A link is worth more than an ordinary unit of the same files: nobody sees both sides in a review.</summary>
    private const int LinkRisk = 30;

    /// <summary>A program has found a break. Whether the consumer feels it is a question for the agent.</summary>
    private const int BreakRisk = 50;

    public static IEnumerable<(AnalysisUnit Unit, bool Fresh, IReadOnlyList<CoverageGap> Left)> Units(
        Guid runId, LimitSettings limits, IReadOnlyList<PlanSource> sources, IReadOnlyList<GraphEdge> edges)
    {
        var groups = edges.Where(static edge => edge.IsCurrent)
            .GroupBy(static edge => (Consumer: edge.Consumer!.Value, Provider: edge.Provider!.Value, Key: UnitKey(edge)));
        foreach (var group in groups)
        {
            var consumer = sources.First(item => item.Settings.Id == group.Key.Consumer);
            var provider = sources.First(item => item.Settings.Id == group.Key.Provider);
            if (!consumer.Settings.Profiles.Contains(AuditProfiles.Contracts) && !provider.Settings.Profiles.Contains(AuditProfiles.Contracts))
            {
                continue;
            }

            var (used, usedLeft) = Take(consumer, Consumers(consumer.Inventory.Contracts, provider.Inventory.Contracts, [.. group]), limits.MaxUnitBytes / 2);
            var (offered, offeredLeft) = Take(provider, Providers(provider.Inventory.Contracts, [.. group]), limits.MaxUnitBytes / 2);
            var hash = AuditPlanner.Hash(ProfileCatalog.Contracts, [.. used, .. offered]);
            yield return (
                new AnalysisUnit
                {
                    RunId = runId,
                    Key = group.Key.Key,
                    Repository = group.Key.Consumer,
                    Profile = AuditProfiles.Contracts,
                    ProfileVersion = ProfileCatalog.Contracts.Version,
                    Files = [.. used.Select(static file => file.Path)],
                    RelatedRepository = group.Key.Provider,
                    RelatedFiles = [.. offered.Select(static file => file.Path)],
                    Bytes = used.Concat(offered).Sum(static file => file.Bytes),
                    ContentHash = hash,
                    Risk = LinkRisk + (group.Any(static edge => edge.Compatibility == Compatibility.Breaking) ? BreakRisk : 0) + used.Concat(offered).Max(static file => file.Risk)
                        + (used.Exists(file => consumer.Changed.Contains(file.Path)) || offered.Exists(file => provider.Changed.Contains(file.Path)) ? AuditPlanner.ChangedRisk : 0),
                },
                !consumer.Checked.Contains(hash),
                [.. Gap(runId, consumer, usedLeft), .. Gap(runId, provider, offeredLeft)]);
        }
    }

    /// <summary>Key of the unit a current link belongs to. Calls written in one file are read together.</summary>
    internal static string UnitKey(GraphEdge edge) =>
        $"{edge.Consumer}>{edge.Provider}/{edge.Type.ToString().ToLowerInvariant()}/{(edge.Type == ContractType.Http ? edge.ConsumerPlaces[0].Path : edge.Contract)}/{AuditProfiles.Contracts}";

    /// <summary>The places of the use first, then the files around them.</summary>
    private static List<string> Consumers(ContractFacts consumer, ContractFacts provider, IReadOnlyList<GraphEdge> edges)
    {
        List<string> files = [.. edges.SelectMany(static edge => edge.ConsumerPlaces).Select(static place => place.Path).Distinct()];
        switch (edges[0].Type)
        {
            case ContractType.Http or ContractType.Grpc or ContractType.Kafka:
                Follow(files, path => Near(consumer, path));
                break;
            case ContractType.Npm:
                files.AddRange(consumer.ImportersOf(edges[0].Contract));
                break;
            default:
                var names = InDirectory(provider, edges[0]).Select(path => provider.Namespaces.GetValueOrDefault(path)).OfType<string>().ToHashSet();
                files.AddRange(consumer.Usings.Where(item => item.Value.Any(names.Contains)).Select(static item => item.Key));
                break;
        }

        return files;
    }

    private static List<string> Providers(ContractFacts provider, IReadOnlyList<GraphEdge> edges)
    {
        List<string> files = [.. edges.SelectMany(static edge => edge.ProviderPlaces).Select(static place => place.Path).Distinct()];
        if (edges[0].IsPackage)
        {
            files.AddRange(InDirectory(provider, edges[0]));
            return files;
        }

        Follow(files, path => Near(provider, path));
        return files;
    }

    /// <summary>In C# the files whose namespace is used, in TypeScript the files that import this one.</summary>
    private static IEnumerable<string> Near(ContractFacts facts, string path)
    {
        if (!path.EndsWith(".cs", StringComparison.Ordinal))
        {
            return facts.ImportersOf(path);
        }

        var projects = facts.ProjectsAround(path).Select(ContractFacts.DirectoryOf).ToList();
        var names = facts.Usings.GetValueOrDefault(path, []).Append(facts.Namespaces.GetValueOrDefault(path)).ToHashSet();
        return facts.Namespaces.Where(item => names.Contains(item.Value) && projects.Exists(directory => item.Key.StartsWith(directory, StringComparison.Ordinal)))
            .Select(static item => item.Key);
    }

    private static IEnumerable<string> InDirectory(ContractFacts provider, GraphEdge edge)
    {
        var directory = ContractFacts.DirectoryOf(edge.ProviderPlaces[0].Path);
        return provider.Files.Keys.Where(path => path.StartsWith(directory, StringComparison.Ordinal)).Order(StringComparer.Ordinal);
    }

    private static void Follow(List<string> files, Func<string, IEnumerable<string>> next)
    {
        var seen = files.ToHashSet(StringComparer.Ordinal);
        var start = 0;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            var end = files.Count;
            for (; start < end; start++)
            {
                files.AddRange(next(files[start]).Order(StringComparer.Ordinal).Where(seen.Add).ToList());
            }
        }
    }

    /// <summary>The nearest files that fit. The first one is always taken: without it there is no question.</summary>
    private static (List<SourceFile> Taken, List<string> Left) Take(PlanSource source, List<string> paths, int maxBytes)
    {
        List<SourceFile> taken = [];
        List<string> left = [];
        long size = 0;
        foreach (var path in paths.Distinct())
        {
            var entry = source.Inventory.Contracts.Files[path];
            if (taken.Count > 0 && size + entry.Size > maxBytes)
            {
                left.Add(path);
                continue;
            }

            size += entry.Size;
            var known = source.Inventory.Files.FirstOrDefault(file => file.Path == path);
            taken.Add(new SourceFile(path, entry.ObjectId, entry.Size, known?.Language ?? default, known?.Risk ?? 0));
        }

        return (taken, left);
    }

    private static IEnumerable<CoverageGap> Gap(Guid runId, PlanSource source, List<string> left) => left.Count == 0 ? [] :
    [
        new CoverageGap
        {
            RunId = runId,
            Repository = source.Settings.Id,
            Kind = GapKind.Deferred,
            Reason = "Too much for the analysis of one link.",
            Files = left.Count,
            Examples = [.. left.Take(CoverageGap.MaxExamples)],
        },
    ];
}
