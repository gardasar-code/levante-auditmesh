using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Tests.Unit.Findings;

public sealed class FindingIdentityTests
{
    private static readonly WorkspaceId Shop = WorkspaceId.Parse("shop");

    private readonly EvidenceAnchor _anchor = new()
    {
        Repository = RepositoryId.Parse("api"),
        Commit = CommitSha.Parse(new string('a', 40)),
        Path = "src/Stock.cs",
        Symbol = "Shop.Stock.Take",
        StartLine = 1,
        EndLine = 5,
        Sha256 = "x",
    };

    [Fact]
    public void Should_Be_The_Same_When_Only_The_Place_In_The_File_Changes()
    {
        var expected = Identity(_anchor);

        Assert.Equal(expected, Identity(_anchor with { StartLine = 10, EndLine = 20, Sha256 = "y", Commit = CommitSha.Parse(new string('b', 40)) }));
        Assert.Equal(expected, Identity(_anchor with { Path = "src/moved/Stock.cs" }));
        Assert.Equal(expected, Identity(_anchor, _anchor with { Symbol = "Shop.Order.Create" }, _anchor with { Symbol = null }));
        Assert.Equal(expected, Identity(_anchor with { Symbol = null }, _anchor));
    }

    [Fact]
    public void Should_Differ_When_The_Defect_Is_Another_One()
    {
        var web = _anchor with { Repository = RepositoryId.Parse("web"), Path = "a.ts", Symbol = "take" };
        string[] all =
        [
            Identity(_anchor), Identity(_anchor with { Symbol = "Shop.Stock.Return" }), Identity(_anchor with { Repository = RepositoryId.Parse("other") }), Identity(_anchor, web),
            Identity(_anchor, web with { Path = "b.ts" }), FindingIdentity.Fingerprint(Shop, "reliability.retry", [_anchor]),
            FindingIdentity.Fingerprint(WorkspaceId.Parse("other"), "reliability.lost-update", [_anchor]),
        ];

        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.Equal(Identity(_anchor, web), Identity(web, _anchor));
    }

    [Fact]
    public void Should_Differ_When_Two_Programs_Have_Code_Outside_Of_Declarations()
    {
        var routes = _anchor with { Path = "src/Api/Program.cs", Symbol = EvidenceAnchor.TopLevel };

        Assert.NotEqual(Identity(routes), Identity(routes with { Path = "src/Admin/Program.cs" }));
        Assert.Equal(Identity(routes), Identity(routes with { StartLine = 3, Sha256 = "y" }));
    }

    [Fact]
    public void Should_Know_The_Profile_When_A_Rule_Is_Given() =>
        Assert.All(AuditProfiles.All, static profile => Assert.All(RuleCatalog.For(profile), rule => Assert.Equal(profile, RuleCatalog.ProfileOf(rule))));

    private static string Identity(params EvidenceAnchor[] anchors) => FindingIdentity.Fingerprint(Shop, "reliability.lost-update", anchors);
}
