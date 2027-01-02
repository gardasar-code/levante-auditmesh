using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Tests.Unit.Access;

public sealed class AccessContextTests
{
    private static readonly WorkspaceId Shop = WorkspaceId.Parse("shop");
    private static readonly WorkspaceId Other = WorkspaceId.Parse("other");
    private static readonly RepositoryId Api = RepositoryId.Parse("api");
    private static readonly RepositoryId Web = RepositoryId.Parse("web");

    [Theory]
    [InlineData(Role.Viewer, new[] { AccessRight.Read })]
    [InlineData(Role.Reviewer, new[] { AccessRight.Read, AccessRight.TriageFindings })]
    [InlineData(Role.Operator, new[]
    {
        AccessRight.Read, AccessRight.TriageFindings, AccessRight.ManageRuns, AccessRight.ManageSchedules, AccessRight.ReadSystem,
    })]
    [InlineData(Role.Admin, new[]
    {
        AccessRight.Read, AccessRight.TriageFindings, AccessRight.ManageRuns, AccessRight.ManageSchedules, AccessRight.ReadSystem, AccessRight.Publish, AccessRight.Remediate,
        AccessRight.Administer,
    })]
    public void Should_Allow_Only_The_Listed_Rights_When_The_Role_Is_Known(Role role, AccessRight[] expected) =>
        Assert.Equal(expected, Enum.GetValues<AccessRight>().Where(right => role.Allows(right)));

    [Fact]
    public void Should_Deny_When_The_Role_Or_The_Right_Is_Unknown()
    {
        Assert.False(default(Role).Allows(AccessRight.Read));
        Assert.False(((Role)99).Allows(AccessRight.Read));
        Assert.False(Role.Admin.Allows((AccessRight)99));
    }

    [Fact]
    public void Should_Report_A_Missing_Object_When_The_Workspace_Is_Outside_The_Scope()
    {
        var access = Create(Role.Admin);

        Assert.Throws<ObjectNotFoundException>(() => access.Demand(AccessRight.Read, Other));
        Assert.Throws<ObjectNotFoundException>(() => access.Demand(AccessRight.Administer, Other));
    }

    [Fact]
    public void Should_Report_A_Forbidden_Action_When_The_Object_Is_Visible() =>
        Assert.Throws<AccessForbiddenException>(() => Create(Role.Viewer).Demand(AccessRight.ManageRuns, Shop));

    [Fact]
    public void Should_Hide_Other_Repositories_When_The_Grant_Is_Limited()
    {
        var access = Create(Role.Operator, Api);

        access.Demand(AccessRight.ManageRuns, Shop, Api);

        Assert.True(access.CanSee(Shop, Api));
        Assert.False(access.CanSee(Shop, Web));
        Assert.Throws<ObjectNotFoundException>(() => access.Demand(AccessRight.Read, Shop, Api, Web));
        Assert.Throws<AccessForbiddenException>(() => access.DemandWholeWorkspace(AccessRight.ManageRuns, Shop));
    }

    [Fact]
    public void Should_Allow_The_Whole_Workspace_When_The_Grant_Is_Not_Limited() =>
        Create(Role.Operator).DemandWholeWorkspace(AccessRight.ManageRuns, Shop);

    private static AccessContext Create(Role role, params RepositoryId[] repositories) => new()
    {
        Actor = "tester",
        Role = role,
        Channel = AccessChannel.Rest,
        Grants = [new WorkspaceGrant { Workspace = Shop, Repositories = repositories.Length == 0 ? null : repositories.ToHashSet() }],
    };
}
