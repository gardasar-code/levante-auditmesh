using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Tests.Unit.Graph;

public sealed class LinkChangesTests
{
    private static readonly RepositoryId Web = RepositoryId.Parse("web");
    private static readonly RepositoryId Api = RepositoryId.Parse("api");
    private static readonly RepositoryId Old = RepositoryId.Parse("old");

    [Fact]
    public void Should_Tell_Added_Removed_And_Changed_Links_When_The_Scopes_Are_Equal()
    {
        var changes = HistoryQueries.Compare(
            [Edge(Web, Api, "a"), Edge(Web, Api, "b"), Edge(Web, Api, "c", "1.0.0"), Edge(Web, null, "d")],
            [Edge(Web, Api, "a") with { ConsumerPlaces = [new GraphPlace("moved.cs", 9)] }, Edge(Web, Api, "c", "2.0.0"), Edge(Web, Api, "d")],
            [Web, Api], sameScope: true);

        Assert.Equal("d", Assert.Single(changes.Added).Contract);
        Assert.Equal(["b", "d"], changes.Removed.Select(static item => item.Contract));
        var changed = Assert.Single(changes.Changed);
        Assert.Equal(("1.0.0", "2.0.0"), (changed.Before.ConsumerVersion, changed.After.ConsumerVersion));
        Assert.Equal((1, 0), (changes.Same, changes.NotCompared));
    }

    [Fact]
    public void Should_Not_Call_A_Link_New_When_Only_The_Scope_Differs()
    {
        // The provider was not in the first audit, and "old" is not in the second one.
        var changes = HistoryQueries.Compare([Edge(Web, null, "a"), Edge(Old, Api, "b")], [Edge(Web, Api, "a")], [Web], sameScope: false);

        Assert.Empty(changes.Added);
        Assert.Empty(changes.Removed);
        Assert.Equal((0, 3), (changes.Same, changes.NotCompared));
    }

    private static GraphEdge Edge(RepositoryId? consumer, RepositoryId? provider, string contract, string? version = null) => new()
    {
        RunId = Guid.Empty,
        Key = $"{consumer}>{provider}/{contract}",
        Consumer = consumer,
        Provider = provider,
        Type = ContractType.Nuget,
        Contract = contract,
        Origin = EdgeOrigin.Static,
        Strength = EdgeStrength.Strong,
        Version = VersionState.Same,
        ConsumerVersion = version,
    };
}
