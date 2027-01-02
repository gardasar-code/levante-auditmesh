using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Graph;

/// <param name="Snapshot">The fixed commit.</param>
/// <param name="Facts">What was found in it.</param>
/// <param name="Earlier">Descriptions of contracts at the commit the audit is compared with. Null when there is none.</param>
public sealed record GraphSource(RunSnapshot Snapshot, ContractFacts Facts, ContractFacts? Earlier = null);

/// <summary>Links the repositories of one run. Unknown things stay visible as unknown.</summary>
public static class GraphBuilder
{
    public static IReadOnlyList<GraphEdge> Build(Guid runId, WorkspaceSettings settings, IReadOnlyList<GraphSource> sources)
    {
        List<LinkSource> links = [.. sources.Select(static source => new LinkSource(source, [.. source.Facts.Offers()], [.. source.Facts.Uses()], [.. source.Earlier?.Offers() ?? []]))];
        List<GraphEdge> edges = [.. Packages(runId, sources), .. Links(runId, settings, links)];
        foreach (var declared in settings.Relationships)
        {
            var consumer = sources.FirstOrDefault(item => item.Snapshot.Repository == declared.Consumer);
            var provider = sources.FirstOrDefault(item => item.Snapshot.Repository == declared.Provider);
            if (consumer is null && provider is null)
            {
                continue;
            }

            var index = edges.FindIndex(edge => edge.Consumer == declared.Consumer && edge.Provider == declared.Provider && edge.Type == declared.Type
                && (edge.Type == ContractType.Http || edge.Contract == declared.Contract));
            if (index >= 0)
            {
                edges[index] = edges[index] with { Origin = EdgeOrigin.DeclaredAndStatic };
                continue;
            }

            edges.Add(new GraphEdge
            {
                RunId = runId,
                Key = Key(declared.Consumer, declared.Provider, declared.Type, declared.Contract),
                Consumer = declared.Consumer,
                Provider = declared.Provider,
                Type = declared.Type,
                Contract = declared.Contract,
                Origin = EdgeOrigin.Declared,
                Strength = EdgeStrength.Unknown,
                Version = VersionState.Unknown,
                ConsumerCommit = consumer?.Snapshot.Commit,
                ProviderCommit = provider?.Snapshot.Commit,
                Note = consumer is null ? "The consumer is not in this run."
                    : provider is null ? "The provider is not in this run."
                    : "The settings name this link, the source shows no use of it.",
            });
        }

        edges.AddRange(Unused(runId, links, edges));
        return [.. edges.DistinctBy(static edge => edge.Key).OrderBy(static edge => edge.Key, StringComparer.Ordinal).Select(edge => ContractComparer.Compare(edge, sources))];
    }

    private static IEnumerable<GraphEdge> Packages(Guid runId, IReadOnlyList<GraphSource> sources)
    {
        // An SDK is an ordinary package of its author.
        var offered = sources.SelectMany(static source => source.Facts.Offered().Select(fact => (Source: source, Fact: fact)))
            .ToLookup(static item => (item.Fact.Type, Name: item.Fact.Name.ToUpperInvariant()));
        foreach (var consumer in sources)
        {
            var uses = consumer.Facts.Used().GroupBy(static fact => (fact.Type, Name: fact.Name.ToUpperInvariant()));
            foreach (var use in uses)
            {
                var providers = offered[(use.Key.Type == ContractType.MsbuildSdk ? ContractType.Nuget : use.Key.Type, use.Key.Name)]
                    .Where(item => item.Source != consumer).ToList();
                foreach (var (provider, package) in providers)
                {
                    var versions = use.Select(static fact => fact.Version).Distinct().ToList();
                    var version = versions.Count == 1 ? versions[0] : null;
                    var state = use.Key.Type == ContractType.Npm && version?.StartsWith("workspace:", StringComparison.Ordinal) == true
                        ? VersionState.Same
                        : PackageVersion.Compare(PackageVersion.LowestOf(version), PackageVersion.Parse(package.Version));
                    yield return new GraphEdge
                    {
                        RunId = runId,
                        Key = Key(consumer.Snapshot.Repository, provider.Snapshot.Repository, use.Key.Type, package.Name),
                        Consumer = consumer.Snapshot.Repository,
                        Provider = provider.Snapshot.Repository,
                        Type = use.Key.Type,
                        Contract = package.Name,
                        Origin = EdgeOrigin.Static,
                        Strength = providers.Count == 1 ? EdgeStrength.Strong : EdgeStrength.Unknown,
                        Version = state,
                        ConsumerVersion = version,
                        ProviderVersion = package.Version,
                        ConsumerCommit = consumer.Snapshot.Commit,
                        ProviderCommit = provider.Snapshot.Commit,
                        ConsumerPlaces = Places(use.Select(static fact => new GraphPlace(fact.Path, fact.Line))),
                        ProviderPlaces = [new GraphPlace(package.Path, package.Line)],
                        Note = providers.Count > 1 ? "Several repositories make this package."
                            : versions.Count > 1 ? "The projects of the consumer use different versions."
                            : state switch
                            {
                                VersionState.ConsumerOlder => "The consumer uses an older version. The current source affects it only after an upgrade.",
                                VersionState.ConsumerNewer => "The consumer uses a version that is newer than the source in this run.",
                                VersionState.Unknown => "The version cannot be told from the source.",
                                _ => null,
                            },
                    };
                }
            }
        }
    }

    /// <summary>Links between running programs. There is no package manager that knows the other side, so the name has to fit.</summary>
    private static IEnumerable<GraphEdge> Links(Guid runId, WorkspaceSettings settings, IReadOnlyList<LinkSource> sources)
    {
        foreach (var consumer in sources)
        {
            foreach (var use in consumer.Uses.GroupBy(static item => (item.Type, item.Contract)))
            {
                var (type, contract) = use.Key;
                var places = Places(use.Select(static item => new GraphPlace(item.Path, item.Line)));
                if (!use.First().IsNamed)
                {
                    yield return Edge(null, EdgeStrength.Unknown, "The source does not show the name, so the other side is not known.");
                    continue;
                }

                var words = Words(type);
                var offers = sources.Where(item => item != consumer).Select(item => (Source: item, Facts: item.Offers.Where(offer => Fits(offer, type, contract)).ToList()))
                    .Where(static item => item.Facts.Count > 0).ToList();
                // A description can be a copy. It counts only when nobody shows the code, and never for somebody who uses the contract.
                var isInCode = offers.Exists(static item => item.Facts.Exists(static fact => !fact.Described));
                var providers = offers.Where(item => isInCode ? item.Facts.Exists(static fact => !fact.Described) : !item.Source.Uses.Any(other => Fits(other, type, contract))).ToList();
                var own = consumer.Offers.Any(offer => !offer.Described && Fits(offer, type, contract));
                if (providers.Count == 0)
                {
                    if (!own)
                    {
                        yield return sources.FirstOrDefault(item => item != consumer && Earlier(item, type, contract) is not null) is { } former
                            ? Edge((former, []), EdgeStrength.Unknown, "The provider offered it at the earlier commit and does not offer it now.")
                            : Edge(null, EdgeStrength.Unknown, $"Nobody in this run {words.Offers}.");
                    }

                    continue;
                }

                // The settings can say which of several services is meant.
                var declared = providers.Where(item => settings.Relationships.Any(relation => relation.Type == type
                    && relation.Consumer == consumer.Repository && relation.Provider == item.Source.Repository
                    && (type == ContractType.Http || relation.Contract == contract || item.Facts.Exists(fact => fact.Contract == relation.Contract)))).ToList();
                foreach (var provider in declared.Count > 0 ? declared : providers)
                {
                    yield return declared.Count > 0 ? Edge(provider, EdgeStrength.Strong, null)
                        : providers.Count > 1 || own ? Edge(provider, EdgeStrength.Unknown, $"Several repositories {words.OfferTheSame}. Name the right one in relationships.")
                        // A service has a name with its package, which nobody else should use.
                        : type == ContractType.Grpc && isInCode && contract.Contains('.', StringComparison.Ordinal) && provider.Facts.Exists(fact => fact.Contract == contract)
                            ? Edge(provider, EdgeStrength.Strong, null)
                        : Edge(provider, EdgeStrength.Weak, $"Only {words.Name} fits. Name the link in relationships to have it checked.");
                }

                GraphEdge Edge((LinkSource Source, List<LinkFact> Facts)? provider, EdgeStrength strength, string? note)
                {
                    // The side with the longer name knows it completely.
                    var name = provider?.Facts.Select(static fact => fact.Contract).Append(contract).MaxBy(static item => item.Length) ?? contract;
                    return new GraphEdge
                    {
                        RunId = runId,
                        Key = Key(consumer.Repository, provider?.Source.Repository, type, name),
                        Consumer = consumer.Repository,
                        Provider = provider?.Source.Repository,
                        Type = type,
                        Contract = name,
                        Origin = strength == EdgeStrength.Strong && settings.Relationships.Any(relation => relation.Type == type && relation.Consumer == consumer.Repository && relation.Provider == provider?.Source.Repository)
                            ? EdgeOrigin.DeclaredAndStatic : EdgeOrigin.Static,
                        Strength = strength,
                        Version = VersionState.NotVersioned,
                        ConsumerCommit = consumer.Source.Snapshot.Commit,
                        ProviderCommit = provider?.Source.Source.Snapshot.Commit,
                        ConsumerPlaces = places,
                        ProviderPlaces = Places(provider?.Facts.Select(static item => new GraphPlace(item.Path, item.Line)) ?? []),
                        Note = note,
                    };
                }
            }
        }
    }

    /// <summary>A contract without a visible consumer is not a contract without consumers.</summary>
    private static IEnumerable<GraphEdge> Unused(Guid runId, IReadOnlyList<LinkSource> sources, List<GraphEdge> edges)
    {
        // An SDK is used and made as different kinds of a package.
        var used = edges.Select(static edge => (edge.Provider, Type: edge.IsPackage ? null : (ContractType?)edge.Type, Contract: edge.Contract.ToUpperInvariant())).ToHashSet();
        foreach (var source in sources)
        {
            foreach (var fact in source.Source.Facts.Offered().Where(fact => !used.Contains((source.Repository, null, fact.Name.ToUpperInvariant()))))
            {
                yield return Edge(fact.Type, fact.Name, [new GraphPlace(fact.Path, fact.Line)], "No consumer in this run. Others can exist.") with { Version = VersionState.Unknown, ProviderVersion = fact.Version };
            }

            foreach (var offer in source.Offers.GroupBy(static item => (item.Type, item.Contract)))
            {
                var (type, contract) = offer.Key;
                var isCopy = offer.All(static fact => fact.Described)
                    && (source.Uses.Any(use => Fits(use, type, contract)) || sources.Any(other => other != source && other.Offers.Any(item => !item.Described && Fits(item, type, contract))));
                if (!isCopy && !used.Contains((source.Repository, type, contract.ToUpperInvariant())))
                {
                    yield return Edge(type, contract, Places(offer.Select(static item => new GraphPlace(item.Path, item.Line))), offer.First().IsNamed
                        ? "No consumer in this run. Others can exist."
                        : "The source does not show the name, so the consumers are not known.");
                }
            }

            // What was described earlier and has no trace now can still have consumers outside of the run.
            foreach (var schema in source.Source.Earlier?.AllSchemas().Where(item => !used.Contains((source.Repository, item.Type, item.Contract.ToUpperInvariant())) && Earlier(source, item.Type, item.Contract) is not null)
                .DistinctBy(static item => (item.Type, item.Contract)) ?? [])
            {
                yield return Edge(schema.Type, schema.Contract, [], "It was described at the earlier commit and is gone. No consumer in this run, others can exist.");
            }

            GraphEdge Edge(ContractType type, string contract, IReadOnlyList<GraphPlace> places, string note) => new()
            {
                RunId = runId,
                Key = Key(null, source.Repository, type, contract),
                Provider = source.Repository,
                Type = type,
                Contract = contract,
                Origin = EdgeOrigin.Static,
                Strength = EdgeStrength.Unknown,
                Version = VersionState.NotVersioned,
                ProviderCommit = source.Source.Snapshot.Commit,
                ProviderPlaces = places,
                Note = note,
            };
        }
    }

    /// <returns>The earlier description of a contract that the repository offered then and does not offer or describe now.</returns>
    private static ContractSchema? Earlier(LinkSource source, ContractType type, string contract) =>
        source.EarlierOffers.Any(offer => Fits(offer, type, contract)) && !source.Offers.Any(offer => Fits(offer, type, contract)) && !source.Uses.Any(use => Fits(use, type, contract))
            && source.Source.Earlier!.SchemasOf(type, contract) is [var first, ..] ? first : null;

    private static bool Fits(LinkFact fact, ContractType type, string contract) => fact.Type == type && fact.IsNamed && (fact.Contract == contract
        || (type == ContractType.Grpc && (IsShort(fact.Contract) || IsShort(contract)) && ShortName(fact.Contract) == ShortName(contract)));

    private static bool IsShort(string service) => !service.Contains('.', StringComparison.Ordinal);

    private static string ShortName(string service) => service[(service.LastIndexOf('.') + 1)..];

    private static (string Offers, string OfferTheSame, string Name) Words(ContractType type) => type switch
    {
        ContractType.Http => ("offers the route", "offer the same route", "the route"),
        ContractType.Grpc => ("implements the service", "offer a service with this name", "the name of the service"),
        _ => ("publishes to the topic", "publish to this topic", "the name of the topic"),
    };

    /// <summary>What a repository offers and uses, collected once.</summary>
    private sealed record LinkSource(GraphSource Source, IReadOnlyList<LinkFact> Offers, IReadOnlyList<LinkFact> Uses, IReadOnlyList<LinkFact> EarlierOffers)
    {
        public RepositoryId Repository => Source.Snapshot.Repository;
    }

    private static string Key(RepositoryId? consumer, RepositoryId? provider, ContractType type, string contract) =>
        $"{consumer?.Value ?? "?"}>{provider?.Value ?? "?"}/{type.ToString().ToLowerInvariant()}/{contract}";

    private static IReadOnlyList<GraphPlace> Places(IEnumerable<GraphPlace> places) =>
        [.. places.Distinct().OrderBy(static place => place.Path, StringComparer.Ordinal).ThenBy(static place => place.Line).Take(20)];
}

/// <summary>Questions to a graph. Every walk is limited and ends in a cycle.</summary>
public static class GraphWalk
{
    /// <param name="edges">The links.</param>
    /// <param name="changed">Where the change is.</param>
    /// <param name="maxDepth">How many links to follow.</param>
    /// <param name="upgraded">As if everybody had upgraded to the current packages.</param>
    /// <returns>Consumers that can feel a change, with the shortest distance.</returns>
    public static IReadOnlyDictionary<RepositoryId, int> Impact(IReadOnlyList<GraphEdge> edges, IEnumerable<RepositoryId> changed, int maxDepth, bool upgraded = false)
    {
        Dictionary<RepositoryId, int> distance = changed.Distinct().ToDictionary(static id => id, static _ => 0);
        var queue = new Queue<RepositoryId>(distance.Keys);
        while (queue.TryDequeue(out var current))
        {
            if (distance[current] == maxDepth)
            {
                continue;
            }

            foreach (var consumer in edges.Where(edge => edge.Provider == current && edge.Consumer is not null && (upgraded || !edge.WaitsForUpgrade)).Select(static edge => edge.Consumer!.Value).Distinct())
            {
                if (distance.TryAdd(consumer, distance[current] + 1))
                {
                    queue.Enqueue(consumer);
                }
            }
        }

        return distance.Where(static item => item.Value > 0).ToDictionary();
    }

    /// <returns>Groups of repositories that depend on each other.</returns>
    public static IReadOnlyList<IReadOnlyList<RepositoryId>> Cycles(IReadOnlyList<GraphEdge> edges)
    {
        var next = edges.Where(static edge => edge.Consumer is not null && edge.Provider is not null).ToLookup(static edge => edge.Consumer!.Value, static edge => edge.Provider!.Value);
        var reachable = next.Select(static item => item.Key).ToDictionary(static id => id, id => Reach(id, next));
        return
        [
            .. reachable.Where(static item => item.Value.Contains(item.Key))
                .Select(item => item.Value.Where(other => reachable.TryGetValue(other, out var back) && back.Contains(item.Key))
                    .OrderBy(static id => id.Value, StringComparer.Ordinal).ToList())
                .DistinctBy(static group => string.Join('|', group))
                .OrderBy(static group => group[0].Value, StringComparer.Ordinal),
        ];
    }

    private static HashSet<RepositoryId> Reach(RepositoryId start, ILookup<RepositoryId, RepositoryId> next)
    {
        HashSet<RepositoryId> seen = [];
        var stack = new Stack<RepositoryId>(next[start]);
        while (stack.TryPop(out var current))
        {
            if (seen.Add(current))
            {
                foreach (var item in next[current])
                {
                    stack.Push(item);
                }
            }
        }

        return seen;
    }
}
