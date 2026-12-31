using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Graph;

/// <param name="Snapshot">The fixed commit.</param>
/// <param name="Facts">What was found in it.</param>
public sealed record GraphSource(RunSnapshot Snapshot, ContractFacts Facts);

/// <summary>Links the repositories of one run. Unknown things stay visible as unknown.</summary>
public static class GraphBuilder
{
    public static IReadOnlyList<GraphEdge> Build(Guid runId, WorkspaceSettings settings, IReadOnlyList<GraphSource> sources)
    {
        List<GraphEdge> edges = [.. Packages(runId, sources), .. Routes(runId, settings, sources)];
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

        edges.AddRange(Unused(runId, sources, edges));
        return [.. edges.DistinctBy(static edge => edge.Key).OrderBy(static edge => edge.Key, StringComparer.Ordinal)];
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

    private static IEnumerable<GraphEdge> Routes(Guid runId, WorkspaceSettings settings, IReadOnlyList<GraphSource> sources)
    {
        foreach (var consumer in sources)
        {
            foreach (var call in consumer.Facts.Calls.GroupBy(static item => (item.Method, item.Route)))
            {
                var contract = $"{call.Key.Method} {call.Key.Route}";
                var places = Places(call.Select(static item => new GraphPlace(item.Path, item.Line)));
                var providers = sources.Where(item => item != consumer && item.Facts.Routes.Any(route => (route.Method, route.Route) == call.Key)).ToList();
                var own = consumer.Facts.Routes.Any(route => (route.Method, route.Route) == call.Key);
                if (providers.Count == 0)
                {
                    if (!own)
                    {
                        yield return Edge(null, EdgeStrength.Unknown, "Nobody in this run offers the route.");
                    }

                    continue;
                }

                // The settings can say which of several services is meant.
                var declared = providers.Where(item => settings.Relationships.Any(relation => relation.Type == ContractType.Http
                    && relation.Consumer == consumer.Snapshot.Repository && relation.Provider == item.Snapshot.Repository)).ToList();
                foreach (var provider in declared.Count > 0 ? declared : providers)
                {
                    yield return declared.Count > 0 ? Edge(provider, EdgeStrength.Strong, null)
                        : providers.Count > 1 || own ? Edge(provider, EdgeStrength.Unknown, "Several repositories offer the same route. Name the right one in relationships.")
                        : Edge(provider, EdgeStrength.Weak, "Only the route fits. Name the link in relationships to have it checked.");
                }

                GraphEdge Edge(GraphSource? provider, EdgeStrength strength, string? note) => new()
                {
                    RunId = runId,
                    Key = Key(consumer.Snapshot.Repository, provider?.Snapshot.Repository, ContractType.Http, contract),
                    Consumer = consumer.Snapshot.Repository,
                    Provider = provider?.Snapshot.Repository,
                    Type = ContractType.Http,
                    Contract = contract,
                    Origin = strength == EdgeStrength.Strong ? EdgeOrigin.DeclaredAndStatic : EdgeOrigin.Static,
                    Strength = strength,
                    Version = VersionState.NotVersioned,
                    ConsumerCommit = consumer.Snapshot.Commit,
                    ProviderCommit = provider?.Snapshot.Commit,
                    ConsumerPlaces = places,
                    ProviderPlaces = Places(provider?.Facts.Routes.Where(route => (route.Method, route.Route) == call.Key).Select(static item => new GraphPlace(item.Path, item.Line)) ?? []),
                    Note = note,
                };
            }
        }
    }

    /// <summary>A contract without a visible consumer is not a contract without consumers.</summary>
    private static IEnumerable<GraphEdge> Unused(Guid runId, IReadOnlyList<GraphSource> sources, List<GraphEdge> edges)
    {
        var used = edges.Select(static edge => (edge.Provider, Contract: edge.Contract.ToUpperInvariant())).ToHashSet();
        foreach (var source in sources)
        {
            foreach (var (type, contract, version, places) in source.Facts.Offered()
                .Select(static fact => (fact.Type, fact.Name, fact.Version, Places([new GraphPlace(fact.Path, fact.Line)])))
                .Concat(source.Facts.Routes.GroupBy(static route => $"{route.Method} {route.Route}")
                    .Select(static group => (ContractType.Http, group.Key, (string?)null, Places(group.Select(static item => new GraphPlace(item.Path, item.Line)))))))
            {
                if (!used.Contains((source.Snapshot.Repository, contract.ToUpperInvariant())))
                {
                    yield return new GraphEdge
                    {
                        RunId = runId,
                        Key = Key(null, source.Snapshot.Repository, type, contract),
                        Provider = source.Snapshot.Repository,
                        Type = type,
                        Contract = contract,
                        Origin = EdgeOrigin.Static,
                        Strength = EdgeStrength.Unknown,
                        Version = type == ContractType.Http ? VersionState.NotVersioned : VersionState.Unknown,
                        ProviderVersion = version,
                        ProviderCommit = source.Snapshot.Commit,
                        ProviderPlaces = places,
                        Note = "No consumer in this run. Others can exist.",
                    };
                }
            }
        }
    }

    private static string Key(RepositoryId? consumer, RepositoryId? provider, ContractType type, string contract) =>
        $"{consumer?.Value ?? "?"}>{provider?.Value ?? "?"}/{type.ToString().ToLowerInvariant()}/{contract}";

    private static IReadOnlyList<GraphPlace> Places(IEnumerable<GraphPlace> places) =>
        [.. places.Distinct().OrderBy(static place => place.Path, StringComparer.Ordinal).ThenBy(static place => place.Line).Take(20)];
}

/// <summary>Questions to a graph. Every walk is limited and ends in a cycle.</summary>
public static class GraphWalk
{
    /// <returns>Consumers that can feel a change, with the shortest distance.</returns>
    public static IReadOnlyDictionary<RepositoryId, int> Impact(IReadOnlyList<GraphEdge> edges, IEnumerable<RepositoryId> changed, int maxDepth)
    {
        Dictionary<RepositoryId, int> distance = changed.Distinct().ToDictionary(static id => id, static _ => 0);
        var queue = new Queue<RepositoryId>(distance.Keys);
        while (queue.TryDequeue(out var current))
        {
            if (distance[current] == maxDepth)
            {
                continue;
            }

            foreach (var consumer in edges.Where(edge => edge.Provider == current && edge.Consumer is not null && edge.Version != VersionState.ConsumerOlder).Select(static edge => edge.Consumer!.Value).Distinct())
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
