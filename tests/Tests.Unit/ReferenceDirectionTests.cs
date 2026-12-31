using System.Reflection;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit;

/// <summary>ADR-002: the domain knows nothing about infrastructure, use cases know nothing about adapters.</summary>
public sealed class ReferenceDirectionTests
{
    [Fact]
    public void Should_Reference_Only_The_Base_Library_When_The_Assembly_Is_The_Domain() =>
        Assert.Empty(ForeignReferences(typeof(CommitSha).Assembly));

    [Fact]
    public void Should_Reference_Only_The_Domain_When_The_Assembly_Is_The_Application() =>
        Assert.Empty(ForeignReferences(typeof(ProductInfo).Assembly).Except(["Levante.AuditMesh.Domain"]));

    private static IEnumerable<string> ForeignReferences(Assembly assembly) => assembly
        .GetReferencedAssemblies()
        .Select(static reference => reference.Name!)
        .Where(static name => !name.StartsWith("System.", StringComparison.Ordinal));
}
