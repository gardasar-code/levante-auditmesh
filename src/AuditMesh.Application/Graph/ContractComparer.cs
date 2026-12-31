using System.Globalization;
using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Graph;

/// <summary>
/// Adds to a link what the descriptions of its contract say: the version, the difference to the earlier commit of the provider and to the
/// description the consumer holds. Every comparison names both commits, both files and the ids of their contents.
/// </summary>
public static class ContractComparer
{
    public static GraphEdge Compare(GraphEdge edge, IReadOnlyList<GraphSource> sources)
    {
        if (edge.IsPackage || edge.Type == ContractType.Configuration || sources.FirstOrDefault(item => item.Snapshot.Repository == edge.Provider) is not { } provider)
        {
            return edge;
        }

        var consumer = sources.FirstOrDefault(item => item.Snapshot.Repository == edge.Consumer);
        var offered = Find(provider.Facts, provider.Snapshot.Repository, provider.Snapshot.Commit, edge);
        var held = consumer is null ? [] : Find(consumer.Facts, consumer.Snapshot.Repository, consumer.Snapshot.Commit, edge);
        var earlier = provider is { Earlier: { } facts, Snapshot.Baseline: { } baseline } ? Find(facts, provider.Snapshot.Repository, baseline, edge) : [];
        List<ContractComparison> comparisons = [];
        if (earlier.Count > 0)
        {
            comparisons.Add(offered.Count > 0 ? Compare(ComparisonBasis.EarlierCommit, earlier, offered)
                : edge.ProviderPlaces.Count > 0 ? Missing(earlier[0])
                : SchemaComparer.Gone(earlier[0]));
        }

        if (held.Count > 0 && offered.Count > 0)
        {
            comparisons.Add(Compare(ComparisonBasis.ConsumerCopy, held, offered));
        }

        var (used, current) = (held is [{ } own] ? own.Place.Version : null, offered is [{ } theirs] ? theirs.Place.Version : null);
        var state = edge.Type == ContractType.Kafka && edge.Consumer is not null ? CompareVersions(used, current) : edge.Version;
        return edge with
        {
            Comparisons = comparisons,
            ConsumerVersion = used,
            ProviderVersion = current,
            Version = state,
            ConsumerPlaces = Add(edge.ConsumerPlaces, held),
            ProviderPlaces = Add(edge.ProviderPlaces, offered),
            Note = Join(edge.Note, edge.Type == ContractType.Http ? null : Explain(edge, offered, held, state)),
        };
    }

    private static List<PlacedSchema> Find(ContractFacts facts, RepositoryId repository, CommitSha commit, GraphEdge edge) =>
    [
        .. facts.SchemasOf(edge.Type, edge.Contract).Select(schema =>
            new PlacedSchema(schema, new SchemaPlace(repository, commit, schema.Path, schema.Line, facts.Files[schema.Path].ObjectId, schema.Version))),
    ];

    private static ContractComparison Compare(ComparisonBasis basis, List<PlacedSchema> before, List<PlacedSchema> after) => (before, after) switch
    {
        ([var old], [var next]) => SchemaComparer.Compare(basis, old, next),
        _ => SchemaComparer.Unclear(
            basis, before[0].Place, after[0].Place,
            $"Several files describe the contract: {string.Join(", ", (before.Count > 1 ? before : after).Select(static item => item.Place.Path).Take(5))}."),
    };

    /// <summary>The contract is still there and only its description is gone.</summary>
    private static ContractComparison Missing(PlacedSchema before) => SchemaComparer.Unclear(
        ComparisonBasis.EarlierCommit, before.Place, null, "The contract is still offered, but no file describes it any more.");

    private static VersionState CompareVersions(string? consumer, string? provider)
    {
        if (consumer is null || provider is null)
        {
            return VersionState.Unknown;
        }

        if (consumer == provider)
        {
            return VersionState.Same;
        }

        return long.TryParse(consumer, NumberStyles.None, CultureInfo.InvariantCulture, out var used) && long.TryParse(provider, NumberStyles.None, CultureInfo.InvariantCulture, out var current)
            ? used < current ? VersionState.ConsumerOlder : VersionState.ConsumerNewer
            : PackageVersion.Compare(PackageVersion.Parse(consumer), PackageVersion.Parse(provider));
    }

    private static string? Explain(GraphEdge edge, List<PlacedSchema> offered, List<PlacedSchema> held, VersionState state)
    {
        if (edge.Contract.StartsWith('{') || edge.ProviderPlaces.Count == 0)
        {
            return null;
        }

        var what = edge.Type == ContractType.Kafka ? "topic" : "service";
        if (offered.Count == 0)
        {
            return $"The provider has no schema of the {what}, so nothing was compared.";
        }

        return edge.Type != ContractType.Kafka ? null
            : offered is [{ Place.Version: null }] ? "The schema of the provider has no version."
            : edge.Consumer is null ? null
            : held.Count == 0 ? "The consumer has no schema of the topic, so its version is not known."
            : held is [{ Place.Version: null }] ? "The schema of the consumer has no version."
            : state == VersionState.ConsumerOlder ? "The consumer has an older schema. New events reach it at once."
            : null;
    }

    private static string? Join(string? first, string? second) => (first, second) switch { (null, _) => second, (_, null) => first, _ => $"{first} {second}" };

    /// <summary>The description belongs to the evidence of its side.</summary>
    private static IReadOnlyList<GraphPlace> Add(IReadOnlyList<GraphPlace> places, List<PlacedSchema> schemas) =>
        [.. places, .. schemas.Where(item => places.All(place => place.Path != item.Place.Path)).Select(static item => new GraphPlace(item.Place.Path, item.Place.Line)).DistinctBy(static place => place.Path)];
}
