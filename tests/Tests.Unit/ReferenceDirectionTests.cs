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

    /// <summary>ADR-015: the process with access to the container engine has as little code as possible.</summary>
    [Fact]
    public void Should_Not_Know_The_Audit_When_The_Assembly_Is_The_Executor() =>
        Assert.Equal(
            ["Levante.AuditMesh.Sandbox", "Levante.AuditMesh.ServiceDefaults"],
            ForeignReferences(typeof(Executor.ExecutorOptions).Assembly).Where(static name => name.StartsWith("Levante.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

    /// <summary>ADR-010: the lock file lists transitive packages too.</summary>
    [Fact]
    public void Should_Not_Need_Aspire_When_The_Host_Is_Shipped()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Levante.AuditMesh.slnx")))
        {
            root = root.Parent ?? throw new InvalidOperationException("The solution was not found.");
        }

        var packages = File.ReadAllText(Path.Combine(root.FullName, "src", "AuditMesh.Host", "packages.lock.json"));

        Assert.DoesNotContain("\"Aspire.", packages, StringComparison.Ordinal);
    }

    private static IEnumerable<string> ForeignReferences(Assembly assembly) => assembly
        .GetReferencedAssemblies()
        .Select(static reference => reference.Name!)
        .Where(static name => !name.StartsWith("System.", StringComparison.Ordinal));
}
