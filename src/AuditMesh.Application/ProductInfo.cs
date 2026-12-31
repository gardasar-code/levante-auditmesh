using System.Reflection;

namespace Levante.AuditMesh.Application;

/// <summary>What is running: goes into the API and into the manifest of every run.</summary>
public sealed record ProductInfo
{
    public required string Name { get; init; }

    /// <summary>Version from the git tag, with the commit after "+".</summary>
    public required string Version { get; init; }

    public ContractVersions Contracts { get; init; } = new();

    public static ProductInfo Current { get; } = new()
    {
        Name = "Levante.AuditMesh",
        Version = typeof(ProductInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "unknown",
    };
}
